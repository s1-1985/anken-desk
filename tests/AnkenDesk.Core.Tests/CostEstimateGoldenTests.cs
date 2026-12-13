using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using AnkenDesk.Core;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>
    /// EstiCompare（元のTypeScript）を同じダミー入力で動かした結果（Fixtures/esticompare-golden.json）と、
    /// C#へ移植した計算の結果が一致するかを確かめる。基準値は元の calculations.ts・App.tsx の computeAutoReconcile・
    /// MultiPatternSheet の reconcilePattern・BatchCompareSheet の reconcilePart・ExcelGrid のスライド転記をNodeで実行して作った。
    /// </summary>
    public sealed class CostEstimateGoldenTests
    {
        private const double Tolerance = 1e-9;

        private static JsonDocument Golden() =>
            JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "esticompare-golden.json")));

        private static CostEstimate Est(JsonElement e) => CostJson.Normalize(CostJson.Deserialize<CostEstimate>(e.GetRawText()));

        private static void Near(double expected, double actual, string what)
        {
            Assert.True(Math.Abs(expected - actual) <= Tolerance, what + ": 期待 " + expected.ToString("R") + " / 実際 " + actual.ToString("R"));
        }

        private static double? Num(JsonElement obj, string name) =>
            obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : (double?)null;

        private static void SameCalc(JsonElement expected, CostCalculation actual, string label)
        {
            var map = new Dictionary<string, double>
            {
                ["rawMaterialCost"] = actual.RawMaterialCost,
                ["scrapValue"] = actual.ScrapValue,
                ["netMaterialCost"] = actual.NetMaterialCost,
                ["totalProcessCost"] = actual.TotalProcessCost,
                ["primeCost"] = actual.PrimeCost,
                ["sgaCost"] = actual.SgaCost,
                ["shippingCostPerUnit"] = actual.ShippingCostPerUnit,
                ["totalOtherExpenses"] = actual.TotalOtherExpenses,
                ["grandTotalUnitPrice"] = actual.GrandTotalUnitPrice,
                ["actualNetMaterialCost"] = actual.ActualNetMaterialCost,
                ["actualTotalProcessCost"] = actual.ActualTotalProcessCost,
                ["actualPrimeCost"] = actual.ActualPrimeCost,
                ["actualShippingCost"] = actual.ActualShippingCost,
                ["actualTotalCost"] = actual.ActualTotalCost,
                ["requiredSellingPrice"] = actual.RequiredSellingPrice,
                ["minRequiredSellingPrice"] = actual.MinRequiredSellingPrice,
                ["suggestedPurchasePriceForClient"] = actual.SuggestedPurchasePriceForClient,
                ["makeupGapAmount"] = actual.MakeupGapAmount,
                ["actualMarkupTotalAllocated"] = actual.ActualMarkupTotalAllocated,
                ["auditVariance"] = actual.AuditVariance,
                ["adjustedSellingPrice"] = actual.AdjustedSellingPrice,
                ["actualProfitRate"] = actual.ActualProfitRate,
                ["actualProfitAmount"] = actual.ActualProfitAmount,
            };
            foreach (var kv in map) Near(expected.GetProperty(kv.Key).GetDouble(), kv.Value, label + "." + kv.Key);
            var pc = expected.GetProperty("processCosts").EnumerateArray().Select(x => x.GetDouble()).ToList();
            var ac = expected.GetProperty("actualProcessCosts").EnumerateArray().Select(x => x.GetDouble()).ToList();
            Assert.Equal(pc.Count, actual.ProcessCosts.Count);
            for (var i = 0; i < pc.Count; i++) Near(pc[i], actual.ProcessCosts[i], label + ".processCosts[" + i + "]");
            for (var i = 0; i < ac.Count; i++) Near(ac[i], actual.ActualProcessCosts[i], label + ".actualProcessCosts[" + i + "]");
        }

        private static void SameEstimate(JsonElement expected, CostEstimate actual, string label)
        {
            Near(expected.GetProperty("baseLotSize").GetDouble(), actual.BaseLotSize, label + ".baseLotSize");
            var m = expected.GetProperty("material");
            Assert.Equal(m.GetProperty("materialName").GetString(), actual.Material.MaterialName);
            Near(m.GetProperty("inputWeightG").GetDouble(), actual.Material.InputWeightG, label + ".inputWeightG");
            Near(m.GetProperty("basePricePerKg").GetDouble(), actual.Material.BasePricePerKg, label + ".basePricePerKg");
            Assert.Equal(Num(m, "actualBasePricePerKg"), actual.Material.ActualBasePricePerKg);
            var l = expected.GetProperty("logistics");
            Near(l.GetProperty("freightPerBox").GetDouble(), actual.Logistics.FreightPerBox, label + ".freightPerBox");
            Assert.Equal(Num(l, "actualFreightPerBox"), actual.Logistics.ActualFreightPerBox);
            var a = expected.GetProperty("adjustments");
            foreach (var (name, value) in new[]
            {
                ("targetUnitPrice", actual.Adjustments.TargetUnitPrice),
                ("sgaRatePercent", actual.Adjustments.SgaRatePercent),
                ("sgaFixedAdjustment", actual.Adjustments.SgaFixedAdjustment),
                ("targetProfitRate", actual.Adjustments.TargetProfitRate),
            })
                Near(a.GetProperty(name).GetDouble(), value, label + "." + name);
            var procs = expected.GetProperty("processes").EnumerateArray().ToList();
            Assert.Equal(procs.Count, actual.Processes.Count);
            for (var i = 0; i < procs.Count; i++)
            {
                var e = procs[i];
                var p = actual.Processes[i];
                var pl = label + ".processes[" + i + "]";
                Assert.Equal(e.GetProperty("processName").GetString(), p.ProcessName);
                Near(e.GetProperty("hourlyRate").GetDouble(), p.HourlyRate, pl + ".hourlyRate");
                Near(e.GetProperty("yieldPerHour").GetDouble(), p.YieldPerHour, pl + ".yieldPerHour");
                Near(e.GetProperty("totalHours").GetDouble(), p.TotalHours, pl + ".totalHours");
                Near(e.GetProperty("kgPrice").GetDouble(), p.KgPrice, pl + ".kgPrice");
                Near(e.GetProperty("directProcessingCost").GetDouble(), p.DirectProcessingCost, pl + ".directProcessingCost");
                Assert.Equal(Num(e, "lumpSumPrice"), p.LumpSumPrice);
                Assert.Equal(Num(e, "actualHourlyRate"), p.ActualHourlyRate);
            }
        }

        [Fact]
        public void 原価計算が元のEstiCompareと一致する()
        {
            using var doc = Golden();
            var count = 0;
            foreach (var c in doc.RootElement.GetProperty("cases").EnumerateArray())
            {
                var name = c.GetProperty("name").GetString()!;
                SameCalc(c.GetProperty("calc"), CostCalculator.Calculate(Est(c.GetProperty("input"))), name);
                count++;
            }
            Assert.True(count >= 8);
        }

        [Fact]
        public void 自動補正が元のEstiCompareと一致する()
        {
            using var doc = Golden();
            var compared = 0;
            foreach (var c in doc.RootElement.GetProperty("cases").EnumerateArray())
            {
                var name = c.GetProperty("name").GetString()!;
                var input = Est(c.GetProperty("input"));
                foreach (var (key, isNew) in new[] { ("reconcileOld", false), ("reconcileNew", true) })
                {
                    var expected = c.GetProperty(key);
                    var actual = CostReconcile.AutoReconcile(input, isNew);
                    if (expected.ValueKind == JsonValueKind.Null)
                    {
                        Assert.False(actual.Success, name + "." + key + " は補正できないはず");
                        continue;
                    }
                    Assert.True(actual.Success, name + "." + key + ": " + actual.Error);
                    SameEstimate(expected, actual.Estimate!, name + "." + key);
                    compared++;
                }
            }
            Assert.True(compared >= 12);
        }

        [Fact]
        public void 複数品番の一発整合が元のEstiCompareと一致する()
        {
            using var doc = Golden();
            foreach (var c in doc.RootElement.GetProperty("cases").EnumerateArray())
            {
                var name = c.GetProperty("name").GetString()!;
                var expected = c.GetProperty("part");
                var (estimate, residual) = CostReconcile.ReconcilePart(Est(c.GetProperty("input")));
                var er = expected.GetProperty("residual");
                if (er.ValueKind == JsonValueKind.Null) Assert.True(double.IsNaN(residual), name);
                else Near(er.GetDouble(), residual, name + ".residual");
                SameEstimate(expected.GetProperty("estimate"), estimate, name + ".part");
            }
        }

        [Fact]
        public void 複数Lotの上書きと一発整合が元のEstiCompareと一致する()
        {
            using var doc = Golden();
            var baseEstimate = Est(doc.RootElement.GetProperty("base"));
            foreach (var p in doc.RootElement.GetProperty("patterns").EnumerateArray())
            {
                var pattern = CostJson.Deserialize<CostLotPattern>(p.GetProperty("input").GetRawText());
                var label = pattern.Label;
                SameCalc(p.GetProperty("merged"), CostCalculator.Calculate(CostCalculator.ApplyPattern(baseEstimate, pattern)), label);
                var (result, residual) = CostReconcile.ReconcilePattern(baseEstimate, pattern);
                Near(p.GetProperty("residual").GetDouble(), residual, label + ".residual");
                var er = p.GetProperty("result");
                Near(er.GetProperty("sgaRatePercent").GetDouble(), result.SgaRatePercent, label + ".sga");
                Near(er.GetProperty("sgaFixedAdjustment").GetDouble(), result.SgaFixedAdjustment, label + ".sgaFixed");
                var rates = er.GetProperty("processRates").EnumerateObject().ToList();
                Assert.Equal(rates.Count, result.ProcessRates.Count);
                foreach (var r in rates)
                {
                    var actual = result.ProcessRates[int.Parse(r.Name)];
                    Assert.Equal(Num(r.Value, "hourlyRate"), actual.HourlyRate);
                    Assert.Equal(Num(r.Value, "kgPrice"), actual.KgPrice);
                    Assert.Equal(Num(r.Value, "lumpSumPrice"), actual.LumpSumPrice);
                    Assert.Equal(Num(r.Value, "directProcessingCost"), actual.DirectProcessingCost);
                }
            }
        }

        [Fact]
        public void スライド転記が元のEstiCompareと一致する()
        {
            using var doc = Golden();
            foreach (var s in doc.RootElement.GetProperty("slides").EnumerateArray())
            {
                var rate = s.GetProperty("rate").GetDouble();
                var result = CostComparison.SlideFromOld(Est(s.GetProperty("old")), Est(s.GetProperty("new")), rate);
                Assert.True(result.Success);
                SameEstimate(s.GetProperty("result"), result.Value, "slide" + rate);
            }
        }
    }
}
