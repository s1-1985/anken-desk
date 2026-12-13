using System;
using System.Collections.Generic;
using System.Linq;
using AnkenDesk.Core;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>EstiCompare移植のうち、元の実装との突き合わせ（CostEstimateGoldenTests）で覆えない部分を手計算で確かめる。値はすべてダミー。</summary>
    public sealed class CostEstimateTests
    {
        // 材料 1000g × 100円/kg = 100、加工 3600円/h ÷ 36個/h = 100 → 直製造原価 200。
        // 利管費 外掛け20% = 50、送料 100円/箱 ÷ 10個 = 10 → 積み上げ単価 260。
        private static CostEstimate Simple(double target = 300)
        {
            var e = CostEstimate.CreateEmpty(new DateTime(2026, 1, 1));
            e.PartNumber = "DUMMY-100";
            e.BaseLotSize = 100;
            e.Material.MaterialName = "ダミー材";
            e.Material.InputWeightG = 1000;
            e.Material.BasePricePerKg = 100;
            e.Processes[0].ProcessName = "加工A";
            e.Processes[0].HourlyRate = 3600;
            e.Processes[0].YieldPerHour = 36;
            e.Logistics.QtyPerBox = 10;
            e.Logistics.FreightPerBox = 100;
            e.Adjustments.SgaRatePercent = 20;
            e.Adjustments.TargetUnitPrice = target;
            return e;
        }

        private static void Near(double expected, double? actual, double tol = 1e-6)
        {
            Assert.True(actual.HasValue, "値がありません");
            Assert.True(Math.Abs(expected - actual!.Value) <= tol, "期待 " + expected + " / 実際 " + actual);
        }

        [Fact]
        public void 積み上げと指標を計算する()
        {
            var calc = CostCalculator.Calculate(Simple());
            Assert.Equal(200, calc.PrimeCost);
            Assert.Equal(50, calc.SgaCost);
            Assert.Equal(10, calc.ShippingCostPerUnit);
            Assert.Equal(260, calc.GrandTotalUnitPrice);
            Assert.Equal(-40, calc.AuditVariance);

            var m = new CostComparisonMetrics(Simple(250), Simple());
            Assert.Equal(210, m.New.Purchase);
            Near(30, m.New.Markup);
            Near(300.0 / 210 * 100 - 100, m.New.Margin);
            Near(-40, m.New.GapToTarget);
            Near(20, m.New.EmbeddedSgaRate);
            Near(1 - 200.0 / 290, m.New.ReconcileMarkup / 100);
            Near(280, m.NewSellFloor);
            Near(120, m.SellRatio);
            Assert.Equal(50, m.SellDiff);
            Assert.False(m.SgaWarning);
        }

        [Fact]
        public void 利管費率が不自然なら警告する()
        {
            var e = Simple();
            e.Adjustments.SgaRatePercent = 4;
            Assert.True(new CostComparisonMetrics(Simple(), e).SgaWarning);
            e.Adjustments.SgaRatePercent = 0;
            Assert.False(new CostComparisonMetrics(Simple(), e).SgaWarning);
        }

        [Fact]
        public void 目標売値から利管費率を逆算する()
        {
            var r = CostReconcile.FitToSellPrice(Simple());
            Assert.True(r.Success);
            Assert.Equal(31.03, r.Value);
            Assert.False(CostReconcile.FitToSellPrice(Simple(0)).Success);
            Assert.Equal("目標売値が積み上げコストより低すぎます。", CostReconcile.FitToSellPrice(Simple(10)).Error);
        }

        [Fact]
        public void 下限利益率を下回る目標単価は引き上げて知らせる()
        {
            var e = Simple(220);
            e.Adjustments.MinProfitRate = 10;
            var r = CostReconcile.AutoReconcile(e, isNew: true);
            Assert.True(r.Success);
            Assert.True(r.RaisedToMinimum);
            Assert.Contains(r.Messages, m => m.StartsWith("【下限利益率アラート】"));
            Assert.True(r.Estimate!.Adjustments.TargetUnitPrice >= 234);
            Assert.Equal(220, e.Adjustments.TargetUnitPrice);
        }

        [Fact]
        public void 賃率だけで合わない旧単価は前提の見直しを知らせる()
        {
            var r = CostReconcile.AutoReconcile(Simple(120), isNew: false);
            Assert.True(r.Success);
            Assert.True(r.Unresolved);
            Assert.Equal(CostReconcile.SgaMin, r.Estimate!.Adjustments.SgaRatePercent);
            Assert.Equal(1000, r.Estimate.Processes[0].HourlyRate);
            Assert.Equal(120, r.Estimate.Adjustments.TargetUnitPrice);
            Assert.Contains(r.Messages, m => m.StartsWith("【辻褄を合わせきれませんでした】"));
        }

        [Fact]
        public void 自動補正で出来高と段取とロック工程は変えない()
        {
            var e = Simple(400);
            e.Processes[0].TotalHours = 2;
            e.Processes[1].ProcessName = "加工B";
            e.Processes[1].HourlyRate = 5000;
            e.Processes[1].YieldPerHour = 50;
            e.Processes[1].Locked = true;
            var r = CostReconcile.AutoReconcile(e, isNew: false);
            Assert.True(r.Success);
            var p = r.Estimate!.Processes;
            Assert.Equal(36, p[0].YieldPerHour);
            Assert.Equal(2, p[0].TotalHours);
            Assert.Equal(0, p[0].HourlyRate % 100);
            Assert.Equal(5000, p[1].HourlyRate);
            Near(400, CostCalculator.Calculate(r.Estimate).GrandTotalUnitPrice, 0.01);
        }

        [Fact]
        public void 実態加工費から反対側の出来高と段取で賃率を逆算する()
        {
            var e = Simple();
            e.Processes[0].ProcessName = "切削";
            e.Processes[0].YieldPerHour = 10;
            e.Processes[0].TotalHours = 1;
            e.Processes[0].ActualProcessingCostPerUnit = 50;
            var opposite = Simple();
            opposite.Processes[0].ProcessName = "切削";
            opposite.Processes[0].YieldPerHour = 20;
            opposite.Processes[0].TotalHours = 2;

            var anchored = CostComparison.InferBreakdownFromCost(e, opposite);
            Assert.Equal(1, anchored.Anchored);
            Assert.Equal(700, anchored.Estimate!.Processes[0].HourlyRate);
            Assert.Equal(20, anchored.Estimate.Processes[0].YieldPerHour);

            var kept = CostComparison.InferBreakdownFromCost(e, Simple());
            Assert.Equal(1, kept.Kept);
            Assert.Equal(500, kept.Estimate!.Processes[0].HourlyRate);
            Assert.Equal(10, kept.Estimate.Processes[0].YieldPerHour);

            e.Processes[0].Locked = true;
            Assert.Null(CostComparison.InferBreakdownFromCost(e, opposite).Estimate);
        }

        [Fact]
        public void 売値と利益率を連動させる()
        {
            var e = Simple(0);
            var bySell = CostComparison.SetTargetUnitPrice(e, 300);
            Assert.Equal(300, bySell.Adjustments.TargetUnitPrice);
            Assert.Equal(30, bySell.Adjustments.TargetProfitRate);
            Assert.Equal(0, CostComparison.SetTargetUnitPrice(e, -1).Adjustments.TargetUnitPrice);

            var byRate = CostComparison.SetTargetProfitRate(e, 30, out var none);
            Assert.Null(none);
            Assert.Equal(300, byRate.Adjustments.TargetUnitPrice);
            var capped = CostComparison.SetTargetProfitRate(e, 100, out var message);
            Assert.Equal(99.99, capped.Adjustments.TargetProfitRate);
            Assert.NotNull(message);

            Assert.Equal(25, CostComparison.SetClientMarkup(e, 20).Adjustments.TargetProfitMarginOff, 9);
            Assert.Equal(0, CostComparison.SetClientMarkup(e, -5).Adjustments.TargetProfitMarginOff);
            Assert.Equal(MarginModes.Margin, CostComparison.ToggleSgaMode(e).Adjustments.SgaCalcMode);
        }

        [Fact]
        public void 内訳対照表は追加と削除と空にした工程を出す()
        {
            var oldE = Simple();
            oldE.Processes[1].ProcessName = "加工B";
            oldE.Processes[1].HourlyRate = 3600;
            oldE.Processes[1].YieldPerHour = 72;
            oldE.Processes[3].ProcessName = "加工D";
            oldE.Processes[3].DirectProcessingCost = 5;
            oldE.Processes[3].CalcMode = CostCalcModes.Direct;
            var newE = Simple();
            newE.Processes[0].HourlyRate = 7200;
            newE.Processes[2].ProcessName = "加工C";
            newE.Processes[2].CalcMode = CostCalcModes.Direct;
            newE.Processes[2].DirectProcessingCost = 3;
            newE.Processes.RemoveAt(3);

            var rows = CostComparison.DiffTable(oldE, newE);
            var a = rows.Single(r => r.Name == "加工A");
            Assert.Equal(100, a.Diff, 6);
            Assert.Equal("100.00%", a.PercentText);
            Assert.Contains("設定賃率: ¥3,600 → ¥7,200/h", a.Note);
            Assert.Equal("-100.00%", rows.Single(r => r.Name == "加工B").PercentText);
            Assert.Equal("新規追加", rows.Single(r => r.Name == "加工C").PercentText);
            var d = rows.Single(r => r.Name == "加工D");
            Assert.Equal("削除", d.PercentText);
            Assert.Equal(5, d.OldValue);
            Assert.Equal("material", rows[0].Kind);
            Assert.Equal("other", rows[rows.Count - 1].Kind);
        }

        [Fact]
        public void 全内訳の転記は品番と設定と材質名と投入量を残す()
        {
            var src = Simple();
            src.Material.MaterialName = "転記元材";
            src.Material.InputWeightG = 5;
            src.Material.BasePricePerKg = 999;
            var dest = Simple(123);
            dest.PartNumber = "DUMMY-200";
            dest.Processes.Clear();
            var r = CostComparison.CopyFullColumn(src, dest);
            Assert.Equal("DUMMY-200", r.PartNumber);
            Assert.Equal(123, r.Adjustments.TargetUnitPrice);
            Assert.Equal("ダミー材", r.Material.MaterialName);
            Assert.Equal(1000, r.Material.InputWeightG);
            Assert.Equal(999, r.Material.BasePricePerKg);
            Assert.Equal(src.Processes.Count, r.Processes.Count);
            Assert.NotSame(src.Processes[0], r.Processes[0]);
            Assert.Equal(6, CostComparison.AddProcess(Simple()).Processes.Last().Index);
            Assert.False(CostComparison.SlideFromOld(src, dest, -100).Success);
        }

        [Fact]
        public void 複数品番の揃える操作()
        {
            var a = new CostBatchPart { Id = "a", Estimate = Simple() };
            var b = new CostBatchPart { Id = "b", Estimate = Simple() };
            b.Estimate.Adjustments.SgaRatePercent = 15;
            b.Estimate.Adjustments.SgaCalcMode = MarginModes.Margin;
            b.Estimate.Material.BasePricePerKg = 120;
            b.Estimate.Processes[0].HourlyRate = 4000;
            var c = new CostBatchPart { Id = "c", Estimate = Simple() };
            c.Estimate.Material.MaterialName = "別の材";
            c.Estimate.Material.BasePricePerKg = 500;
            var parts = new List<CostBatchPart> { a, b, c };

            Assert.True(CostBatch.SgaDiffers(parts));
            Assert.True(CostBatch.MaterialPriceDiffers(parts, a));
            Assert.False(CostBatch.MaterialPriceDiffers(parts, c));
            Assert.True(CostBatch.ProcessRateDiffers(parts, "加工A"));

            var sga = CostBatch.AlignSga(parts);
            Assert.False(CostBatch.SgaDiffers(sga));
            var mat = CostBatch.AlignMaterialPrice(parts);
            Assert.Equal(100, mat[1].Estimate.Material.BasePricePerKg);
            Assert.Equal(500, mat[2].Estimate.Material.BasePricePerKg);
            Assert.Equal(120, b.Estimate.Material.BasePricePerKg);
            Assert.False(CostBatch.ProcessRateDiffers(CostBatch.AlignProcessRate(parts, "加工A"), "加工A"));

            var added = CostBatch.AddProcessToAll(parts, "追加工程");
            Assert.All(added, p => Assert.Contains(p.Estimate.Processes, x => x.ProcessName == "追加工程"));
            Assert.Equal(new[] { "加工A", "追加工程" }, CostBatch.ProcessNames(added));
            var removed = CostBatch.RemoveProcessFromAll(added, "加工A");
            Assert.Equal(new[] { "追加工程" }, CostBatch.ProcessNames(removed));
            Assert.Equal(0, removed[1].Estimate.Processes[0].HourlyRate);

            var all = CostBatch.ReconcileAll(new[] { a, new CostBatchPart { Id = "z", Estimate = Simple(0) } });
            Near(300, CostCalculator.Calculate(all[0].Part.Estimate).GrandTotalUnitPrice, 0.01);
            Assert.True(double.IsNaN(all[1].Residual));
        }

        [Fact]
        public void 複数Lotの基準と実態利益率()
        {
            var baseEst = Simple();
            var small = CostCalculator.CreatePatternFromEstimate(baseEst, "小", 50);
            var large = CostCalculator.CreatePatternFromEstimate(baseEst, "大", 5000);
            Assert.Same(small, CostMultiLot.ReferencePattern(new[] { large, small }));
            Assert.Equal(3600, small.ProcessRates[1].HourlyRate);
            var changed = CostMultiLot.SetRate(small, 1, CostCalcModes.Standard, 4200);
            Assert.Equal(4200, changed.ProcessRates[1].HourlyRate);
            Assert.Equal(3600, small.ProcessRates[1].HourlyRate);

            large.ActualPurchasePrice = 130;
            var calc = CostCalculator.Calculate(CostCalculator.ApplyPattern(baseEst, large));
            Near(calc.GrandTotalUnitPrice / 130 * 100 - 100, CostMultiLot.ActualMargin(large, calc));
            Assert.NotNull(CostMultiLot.ReconcileRate(baseEst, large, calc));
        }

        [Fact]
        public void JSONはEstiCompareと同じ項目名で読み書きする()
        {
            var p = CostCalculator.CreatePatternFromEstimate(Simple(), "小", 50);
            var json = CostJson.Serialize(p);
            Assert.Contains("\"processRates\":{\"1\":{\"hourlyRate\":3600}}", json);
            var back = CostJson.Deserialize<CostLotPattern>(json);
            Assert.Equal(3600, back.ProcessRates[1].HourlyRate);

            var e = CostJson.Normalize(CostJson.Deserialize<CostEstimate>(CostJson.Serialize(Simple())));
            Assert.Equal(260, CostCalculator.Calculate(e).GrandTotalUnitPrice);
            Assert.DoesNotContain("calcMode", CostJson.Serialize(Simple()));
            Assert.Contains("価格交渉用アジェンダ確認メール", CostComparison.DraftNegotiationMail(Simple(), Simple()));
        }

        [Fact]
        public void JavaScriptと同じ丸め()
        {
            Assert.Equal(-2, CostCalculator.JsRound(-2.5));
            Assert.Equal(3, CostCalculator.JsRound(2.5));
            Assert.Equal(1.01, CostCalculator.Fixed2(1.005 + 1e-12));
            Assert.Equal(3500, CostCalculator.Round100(3450));
            Assert.Equal(1.235, CostCalculator.R3(1.2345 + 1e-12));
        }
    }
}
