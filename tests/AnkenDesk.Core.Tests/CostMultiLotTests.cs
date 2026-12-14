using System;
using System.Collections.Generic;
using System.Linq;
using AnkenDesk.Core;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>複数Lot見積の操作と、機能間の品番取込。ダミーデータのみ。</summary>
    public sealed class CostMultiLotTests
    {
        private static CostEstimate Est(string partNumber, double rate, double lot = 100)
        {
            var e = CostEstimate.CreateEmpty(new DateTime(2026, 1, 1));
            e.PartNumber = partNumber;
            e.PartName = "ダミー品";
            e.BaseLotSize = lot;
            e.LotUnit = "個";
            e.Material.InputWeightG = 1000;
            e.Material.BasePricePerKg = 100;
            e.Processes[0].ProcessName = "加工A";
            e.Processes[0].HourlyRate = rate;
            e.Processes[0].YieldPerHour = 36;
            e.Processes[0].TotalHours = 1;
            e.Processes[1].ProcessName = "加工B";
            e.Processes[1].CalcMode = CostCalcModes.Kg;
            e.Processes[1].KgPrice = 50;
            e.Adjustments.SgaRatePercent = 20;
            return e;
        }

        [Fact]
        public void 新規のベースは基準数0で白紙のLotは3件()
        {
            var b = CostMultiLot.NewBase(new DateTime(2026, 1, 1));
            Assert.Equal(0, b.BaseLotSize);
            Assert.Equal(5, b.Processes.Count);
            var seeds = CostMultiLot.SeedPatterns();
            Assert.Equal(new[] { "パターン1", "パターン2", "パターン3" }, seeds.Select(p => p.Label));
            Assert.Equal(3, seeds.Select(p => p.Id).Distinct().Count());
            Assert.All(seeds, p => Assert.Equal(15, p.SgaRatePercent));
        }

        [Fact]
        public void Lotの追加と複製は上限20件で止まる()
        {
            var list = CostMultiLot.SeedPatterns().ToList();
            list[1].BaseLotSize = 500;
            list[1].ProcessRates[1] = new CostPatternRate { HourlyRate = 3000 };

            var dup = CostMultiLot.DuplicatePattern(list, list[1].Id);
            Assert.Equal(4, dup.Count);
            Assert.Equal("パターン2(複製)", dup[2].Label);
            Assert.Equal(500, dup[2].BaseLotSize);
            Assert.NotEqual(dup[1].Id, dup[2].Id);
            dup[2].ProcessRates[1].HourlyRate = 9999;
            Assert.Equal(3000, dup[1].ProcessRates[1].HourlyRate);

            var added = CostMultiLot.AddPattern(dup, "本");
            Assert.Equal("パターン5", added[4].Label);
            Assert.Equal("本", added[4].LotUnit);

            while (added.Count < CostMultiLot.MaxPatterns) added = CostMultiLot.AddPattern(added, "個");
            Assert.Throws<InvalidOperationException>(() => CostMultiLot.AddPattern(added, "個"));
            Assert.Throws<InvalidOperationException>(() => CostMultiLot.DuplicatePattern(added, added[0].Id));
        }

        [Fact]
        public void 品番取込はベースを差し替え各Lotの単価を取込元の単価にする()
        {
            var lots = CostMultiLot.SeedPatterns();
            lots[0].BaseLotSize = 100;
            lots[0].TargetUnitPrice = 250;
            lots[0].ProcessRates[9] = new CostPatternRate { HourlyRate = 1 };
            lots[1].LotUnit = "";

            var src = Est("DUMMY-001", 3600);
            var (b, ps) = CostMultiLot.ImportBase(src, lots);

            Assert.Equal("DUMMY-001", b.PartNumber);
            Assert.NotSame(src, b);
            Assert.Equal(3, ps.Count);
            Assert.Equal(100, ps[0].BaseLotSize);
            Assert.Equal(250, ps[0].TargetUnitPrice);
            Assert.Equal("個", ps[1].LotUnit);
            foreach (var p in ps)
            {
                Assert.Equal(new[] { 1, 2 }, p.ProcessRates.Keys.OrderBy(k => k));
                Assert.Equal(3600, p.ProcessRates[1].HourlyRate);
                Assert.Equal(50, p.ProcessRates[2].KgPrice);
            }
            ps[0].ProcessRates[1].HourlyRate = 1;
            Assert.Equal(3600, ps[1].ProcessRates[1].HourlyRate);
            Assert.Equal(9, lots[0].ProcessRates.Keys.Single());
        }

        [Fact]
        public void Lotが無いときの品番取込は白紙のLot3件を作る()
        {
            var (_, ps) = CostMultiLot.ImportBase(Est("DUMMY-001", 3600), new List<CostLotPattern>());
            Assert.Equal(3, ps.Count);
            Assert.All(ps, p => Assert.Equal(3600, p.ProcessRates[1].HourlyRate));
        }

        [Fact]
        public void 工程の追加と削除()
        {
            var b = Est("DUMMY-001", 3600);
            var added = CostMultiLot.AddProcessRow(b);
            Assert.Equal(6, added.Processes.Count);
            Assert.Equal(6, added.Processes.Last().Index);
            Assert.Equal(5, b.Processes.Count);

            var lots = new List<CostLotPattern> { CostCalculator.CreatePatternFromEstimate(b, "L1", 100) };
            var (nb, nps) = CostMultiLot.DeleteProcess(b, lots, 1);
            Assert.Equal("", nb.Processes[0].ProcessName);
            Assert.Equal(0, nb.Processes[0].HourlyRate);
            Assert.Equal(5, nb.Processes.Count);
            Assert.False(nps[0].ProcessRates.ContainsKey(1));
            Assert.True(nps[0].ProcessRates.ContainsKey(2));
            Assert.True(lots[0].ProcessRates.ContainsKey(1));
            Assert.Equal("加工A", b.Processes[0].ProcessName);
        }

        [Fact]
        public void 単価の読み出しと最小ロット比()
        {
            var p = CostCalculator.CreateBlankPattern("L");
            Assert.Null(CostMultiLot.RateOf(p, 1, CostCalcModes.Standard));
            p = CostMultiLot.SetRate(p, 1, CostCalcModes.Kg, 12.5);
            Assert.Equal(12.5, CostMultiLot.RateOf(p, 1, CostCalcModes.Kg));
            Assert.Null(CostMultiLot.RateOf(p, 1, CostCalcModes.Standard));

            Assert.Equal(-20, CostMultiLot.DiscountPercent(100, 80, false)!.Value, 9);
            Assert.Null(CostMultiLot.DiscountPercent(100, 80, true));
            Assert.Null(CostMultiLot.DiscountPercent(0, 80, false));
        }

        [Fact]
        public void Lot別単価のJSONは番号キーで読み書きし数字でないキーは読み飛ばす()
        {
            var p = CostCalculator.CreateBlankPattern("L");
            p.ProcessRates[2] = new CostPatternRate { KgPrice = 1.5 };
            p.ProcessRates[10] = new CostPatternRate { HourlyRate = 4200 };
            var json = CostJson.Serialize(p);
            Assert.Contains("\"processRates\":{\"2\":{\"kgPrice\":1.5},\"10\":{\"hourlyRate\":4200}}", json);

            var back = CostJson.Deserialize<CostLotPattern>(json);
            Assert.Equal(new[] { 2, 10 }, back.ProcessRates.Keys.OrderBy(k => k));
            Assert.Equal(4200, back.ProcessRates[10].HourlyRate);

            var odd = CostJson.Deserialize<CostLotPattern>("{\"id\":\"x\",\"label\":\"L\",\"processRates\":{\"a\":{\"hourlyRate\":1},\"3\":{\"hourlyRate\":2}}}");
            Assert.Equal(3, odd.ProcessRates.Keys.Single());
        }

        private static CostScenario Scenario(string kind, string name, CostScenarioData data, bool damaged = false) => new CostScenario
        {
            Id = Guid.NewGuid(),
            Kind = kind,
            Name = name,
            Data = data,
            IsDamaged = damaged,
        };

        [Fact]
        public void 取込元は自分の種類を除き中身の無いものと壊れたものを出さない()
        {
            var oldEst = Est("DUMMY-OLD", 3000);
            var compare = Scenario(CostScenarioKinds.Compare, "比較A", CostScenarioData.ForCompare(oldEst, Est("DUMMY-NEW", 4000)));
            var emptyCompare = Scenario(CostScenarioKinds.Compare, "空", CostScenarioData.ForCompare(CostEstimate.CreateEmpty(DateTime.Today), CostEstimate.CreateEmpty(DateTime.Today)));
            var damaged = Scenario(CostScenarioKinds.Compare, "壊れ", CostScenarioData.ForCompare(oldEst, oldEst), damaged: true);
            var unnamed = Est("", 3000);
            unnamed.PartNumber = "";
            var batch = Scenario(CostScenarioKinds.Batch, "まとめ", CostScenarioData.ForBatch(new[]
            {
                CostBatch.PartFrom(Est("DUMMY-B1", 3000), 321, null),
                CostBatch.PartFrom(unnamed, null, null),
                CostBatch.NewBlankPart(DateTime.Today),
            }, "仕入先G"));
            var multi = Scenario(CostScenarioKinds.MultiLot, "Lot表", CostScenarioData.ForMultiLot(Est("DUMMY-M", 3000), CostMultiLot.SeedPatterns()));
            var all = new[] { compare, emptyCompare, damaged, batch, multi };

            var forMulti = CostImport.SourcesFor(CostScenarioKinds.MultiLot, all);
            Assert.Equal(new[] { "DUMMY-NEW", "DUMMY-OLD", "DUMMY-B1", "品番2" }, forMulti.Select(s => s.Label));
            Assert.DoesNotContain(forMulti, s => s.Group == CostImport.GroupMultiLot);
            var newSrc = forMulti[0];
            Assert.Equal("比較A / 新単価", newSrc.SubLabel);
            Assert.Equal(CostCalculator.Calculate(oldEst).GrandTotalUnitPrice, newSrc.OldUnitPrice!.Value, 9);
            Assert.Equal(compare.Id, newSrc.SourceScenarioId);
            Assert.Null(forMulti[1].OldUnitPrice);
            Assert.Equal(321, forMulti[2].OldUnitPrice);
            Assert.Equal("まとめ / ダミー品", forMulti[2].SubLabel);

            var forBatch = CostImport.SourcesFor(CostScenarioKinds.Batch, all);
            Assert.Equal(new[] { "DUMMY-NEW", "DUMMY-OLD", "DUMMY-M" }, forBatch.Select(s => s.Label));
            Assert.Equal(CostImport.GroupMultiLot, forBatch[2].Group);
            Assert.Equal("Lot表 / 複数Lotベース", forBatch[2].SubLabel);
        }
    }
}
