using System;
using System.Collections.Generic;
using System.Linq;
using AnkenDesk.Core;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>複数品番同時比較の画面が使う補助。ダミーデータのみ。</summary>
    public sealed class CostBatchTests
    {
        private static CostEstimate Est(string partNumber, double rate)
        {
            var e = CostEstimate.CreateEmpty(new DateTime(2026, 1, 1));
            e.PartNumber = partNumber;
            e.Material.InputWeightG = 1000;
            e.Material.BasePricePerKg = 100;
            e.Processes[0].ProcessName = "加工A";
            e.Processes[0].HourlyRate = rate;
            e.Processes[0].YieldPerHour = 36;
            e.Adjustments.SgaRatePercent = 20;
            return e;
        }

        [Fact]
        public void 品番の追加は上限10件で止まり取込元の旧単価を引き継ぐ()
        {
            var id = Guid.NewGuid();
            var src = new CostImportSource { Estimate = Est("DUMMY-001", 3600), OldUnitPrice = 250, SourceScenarioId = id };
            var part = CostBatch.PartFrom(src);
            Assert.Equal(250, part.OldUnitPrice);
            Assert.Equal(id.ToString(), part.SourceScenarioId);
            Assert.NotSame(src.Estimate, part.Estimate);

            var list = new List<CostBatchPart>();
            for (var i = 0; i < CostBatch.MaxParts; i++) list = CostBatch.AddPart(list, CostBatch.NewBlankPart(DateTime.Today));
            Assert.Equal(CostBatch.MaxParts, list.Count);
            Assert.Throws<InvalidOperationException>(() => CostBatch.AddPart(list, part));
        }

        [Fact]
        public void 一つの品番にだけ工程を足す()
        {
            var a = CostBatch.PartFrom(Est("DUMMY-A", 3600), null, null);
            var b = CostBatch.PartFrom(Est("DUMMY-B", 3600), null, null);
            var next = CostBatch.AddProcessToPart(new[] { a, b }, b.Id, "検査");
            Assert.DoesNotContain(next[0].Estimate.Processes, p => p.ProcessName == "検査");
            Assert.Contains(next[1].Estimate.Processes, p => p.ProcessName == "検査");
            Assert.DoesNotContain(b.Estimate.Processes, p => p.ProcessName == "検査");
        }

        [Fact]
        public void 架空利管費率と改定率と実利益率()
        {
            var e = Est("DUMMY-001", 3600);
            e.Adjustments.SgaCalcMode = MarginModes.Markup;
            e.Adjustments.OtherAdjustment = 2;
            e.Logistics.QtyPerBox = 100;
            e.Logistics.FreightPerBox = 500;
            var calc = CostCalculator.Calculate(e);
            Assert.True(calc.ShippingCostPerUnit > 0); // 送料を差し引く処理を確かめるため、送料のある入力にする
            var (rate, alt) = CostBatch.ApparentSgaRate(e, calc);
            var baseSell = calc.GrandTotalUnitPrice - calc.ShippingCostPerUnit - 2;
            // EstiCompareの外掛けは売価に対する率、内掛けは原価に対する率。
            Assert.Equal((1 - calc.PrimeCost / baseSell) * 100, rate!.Value, 9);
            Assert.Equal((baseSell / calc.PrimeCost - 1) * 100, alt!.Value, 9);

            var empty = CostEstimate.CreateEmpty(DateTime.Today);
            Assert.Null(CostBatch.ApparentSgaRate(empty, CostCalculator.Calculate(empty)).Rate);

            Assert.Equal(10, CostBatch.RevisionPercent(100, 110)!.Value, 9);
            Assert.Null(CostBatch.RevisionPercent(null, 110));
            Assert.Null(CostBatch.RevisionPercent(0, 110));

            e.Adjustments.ActualPurchasePrice = 100;
            var c2 = CostCalculator.Calculate(e);
            Assert.Equal((c2.GrandTotalUnitPrice / 100 - 1) * 100, CostBatch.ActualMargin(e, c2)!.Value, 9);
            Assert.Null(CostBatch.ActualMargin(empty, CostCalculator.Calculate(empty)));
        }
    }
}
