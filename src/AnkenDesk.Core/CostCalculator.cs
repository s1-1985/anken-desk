using System;
using System.Collections.Generic;
using System.Linq;

namespace AnkenDesk.Core
{
    /// <summary>
    /// EstiCompare の calculations.ts を移植した原価計算。
    /// 数値はJavaScriptと同じdouble。丸めもJavaScriptの Math.round / toFixed(2) と同じ結果になるようにしてある。
    /// </summary>
    public static class CostCalculator
    {
        // ─── JavaScript互換の丸め ─────────────────────────────────────────
        /// <summary>JavaScriptの Math.round（0.5は+∞方向。-2.5 → -2）。</summary>
        public static double JsRound(double x)
        {
            if (double.IsNaN(x) || double.IsInfinity(x)) return x;
            return Math.Floor(x + 0.5);
        }

        /// <summary>parseFloat(x.toFixed(2)) に相当（小数2桁、0.5は0から遠い方向）。</summary>
        public static double Fixed2(double x)
        {
            if (double.IsNaN(x) || double.IsInfinity(x)) return x;
            return Math.Round(x, 2, MidpointRounding.AwayFromZero);
        }

        /// <summary>Math.round(x * 100) / 100。</summary>
        public static double Round2(double x) => JsRound(x * 100) / 100;

        /// <summary>計算結果の端数処理（小数第3位まで）。</summary>
        public static double R3(double x) => JsRound(x * 1000) / 1000;

        /// <summary>100円単位の丸め（Math.round(x/100)*100）。</summary>
        public static double Round100(double x) => JsRound(x / 100) * 100;

        // ─── 外掛け / 内掛け ─────────────────────────────────────────────
        /// <summary>原価と率から売価を求める。</summary>
        public static double SellFromCost(double cost, double ratePercent, string mode)
        {
            var r = ratePercent / 100;
            if (MarginModes.Normalize(mode) == MarginModes.Markup) return r < 1 ? cost / (1 - r) : 0;
            return cost * (1 + r);
        }

        /// <summary>原価と売価から率(%)を求める。</summary>
        public static double RateFromCostSell(double cost, double sell, string mode)
        {
            if (cost <= 0 || sell <= 0) return 0;
            return MarginModes.Normalize(mode) == MarginModes.Markup
                ? (1 - cost / sell) * 100
                : (sell / cost - 1) * 100;
        }

        /// <summary>売価と率から原価を逆算する。</summary>
        public static double CostFromSell(double sell, double ratePercent, string mode)
        {
            var r = ratePercent / 100;
            if (MarginModes.Normalize(mode) == MarginModes.Markup) return r < 1 ? sell * (1 - r) : 0;
            return r > -1 ? sell / (1 + r) : 0;
        }

        /// <summary>率を別方式へ換算する。from は元の方式（外→内 / 内→外）。</summary>
        public static double ConvertRate(double ratePercent, string from)
        {
            var r = ratePercent / 100;
            if (MarginModes.Normalize(from) == MarginModes.Markup) return r < 1 ? r / (1 - r) * 100 : 0;
            return r / (1 + r) * 100;
        }

        public static string ResolveCalcMode(CostProcessRow proc)
        {
            if (!string.IsNullOrEmpty(proc.CalcMode)) return proc.CalcMode!;
            if (proc.IsDirectInput) return CostCalcModes.Direct;
            if (proc.KgPrice > 0) return CostCalcModes.Kg;
            return CostCalcModes.Standard;
        }

        // ─── 工程の加工費 ─────────────────────────────────────────────────
        /// <summary>客提示用の加工費/個。</summary>
        public static double ClientProcessCost(CostProcessRow proc, double finishedWeightG, double baseLotSize)
        {
            if (!proc.HasName) return 0;
            switch (ResolveCalcMode(proc))
            {
                case CostCalcModes.Direct:
                    return proc.DirectProcessingCost;
                case CostCalcModes.Kg:
                    return finishedWeightG / 1000 * proc.KgPrice;
                case CostCalcModes.Lump:
                    return baseLotSize > 0 ? (proc.LumpSumPrice ?? 0) / baseLotSize : 0;
                default:
                    {
                        var perUnit = proc.YieldPerHour > 0 ? 1 / proc.YieldPerHour : 0;
                        var setup = baseLotSize > 0 ? proc.TotalHours / baseLotSize : 0;
                        return (perUnit + setup) * proc.HourlyRate;
                    }
            }
        }

        /// <summary>実態の加工費/個。実態値が空なら客提示用の値を使う。</summary>
        public static double ActualProcessCost(CostProcessRow proc, double finishedWeightG, double baseLotSize)
        {
            if (!proc.HasName) return 0;
            if (proc.ActualProcessingCostPerUnit is double direct && direct > 0) return direct;
            switch (ResolveCalcMode(proc))
            {
                case CostCalcModes.Direct:
                    return proc.ActualDirectProcessingCost ?? proc.DirectProcessingCost;
                case CostCalcModes.Kg:
                    return finishedWeightG / 1000 * (proc.ActualKgPrice ?? proc.KgPrice);
                case CostCalcModes.Lump:
                    return baseLotSize > 0 ? (proc.ActualLumpSumPrice ?? proc.LumpSumPrice ?? 0) / baseLotSize : 0;
                default:
                    {
                        var rate = proc.ActualHourlyRate ?? proc.HourlyRate;
                        var hours = proc.ActualTotalHours ?? proc.TotalHours;
                        var yield = proc.ActualYieldPerHour ?? proc.YieldPerHour;
                        var perUnit = yield > 0 ? 1 / yield : 0;
                        var setup = baseLotSize > 0 ? hours / baseLotSize : 0;
                        return (perUnit + setup) * rate;
                    }
            }
        }

        /// <summary>1工程の加工費/個を、サイクル費と段取費に分ける（なぜ小ロットが高いかの説明用）。kgは0。</summary>
        public static CostProcessBreakdown ProcessBreakdown(CostProcessRow proc, double baseLotSize)
        {
            if (!proc.HasName) return new CostProcessBreakdown(0, 0);
            switch (ResolveCalcMode(proc))
            {
                case CostCalcModes.Direct:
                    return new CostProcessBreakdown(proc.DirectProcessingCost, 0);
                case CostCalcModes.Kg:
                    return new CostProcessBreakdown(0, 0);
                case CostCalcModes.Lump:
                    return new CostProcessBreakdown(0, baseLotSize > 0 ? (proc.LumpSumPrice ?? 0) / baseLotSize : 0);
                default:
                    {
                        var cycle = proc.YieldPerHour > 0 ? proc.HourlyRate / proc.YieldPerHour : 0;
                        var setup = baseLotSize > 0 ? proc.TotalHours * proc.HourlyRate / baseLotSize : 0;
                        return new CostProcessBreakdown(cycle, setup);
                    }
            }
        }

        // ─── 見積全体 ─────────────────────────────────────────────────────
        public static CostCalculation Calculate(CostEstimate est)
        {
            var material = est.Material;
            var logistics = est.Logistics;
            var adj = est.Adjustments;
            var lot = est.BaseLotSize;

            // 1. 客提示用
            var rawMaterialCost = material.InputWeightG / 1000 * material.BasePricePerKg;
            var scrapValue = material.ScrapWeightG / 1000 * material.ScrapPricePerKg;
            var netMaterialCost = Math.Max(0, rawMaterialCost - scrapValue);

            var processCosts = est.Processes.Select(p => ClientProcessCost(p, est.FinishedWeightG, lot)).ToList();
            var totalProcessCost = processCosts.Sum();
            var primeCost = netMaterialCost + totalProcessCost;

            var sgaRate = adj.SgaRatePercent / 100;
            var sgaBase = adj.Mode == MarginModes.Markup
                ? (sgaRate < 1 ? primeCost * sgaRate / (1 - sgaRate) : 0)
                : primeCost * sgaRate;
            var sgaCost = sgaBase + adj.SgaFixedAdjustment;

            var useDirectShip = logistics.DirectShippingPerUnit is double ds && ds > 0;
            var shipping = useDirectShip
                ? logistics.DirectShippingPerUnit!.Value
                : (logistics.QtyPerBox > 0 ? logistics.FreightPerBox / logistics.QtyPerBox : 0);

            var grandTotal = primeCost + sgaCost + shipping + adj.OtherAdjustment;

            // 2. 実態
            var actualRawMaterialPrice = material.ActualBasePricePerKg ?? material.BasePricePerKg;
            var actualRawMaterialCost = material.InputWeightG / 1000 * actualRawMaterialPrice;
            var actualNetMaterialCost = Math.Max(0, actualRawMaterialCost - scrapValue);
            var actualProcessCosts = est.Processes.Select(p => ActualProcessCost(p, est.FinishedWeightG, lot)).ToList();
            var actualTotalProcessCost = actualProcessCosts.Sum();
            var actualPrimeCost = actualNetMaterialCost + actualTotalProcessCost;
            var actFreight = logistics.ActualFreightPerBox ?? logistics.FreightPerBox;
            var actualShipping = useDirectShip
                ? logistics.DirectShippingPerUnit!.Value
                : (logistics.QtyPerBox > 0 ? actFreight / logistics.QtyPerBox : 0);
            var baseActualPrimeCost = adj.ActualPurchasePrice > 0 ? adj.ActualPurchasePrice : actualPrimeCost;
            var actualTotalCost = baseActualPrimeCost + actualShipping;

            // 3. 利益率と提示原価
            var targetProfit = adj.TargetProfitRate / 100;
            var minProfit = (adj.MinProfitRate ?? 0) / 100;
            var clientMargin = adj.TargetProfitMarginOff / 100;
            var requiredSellingPrice = targetProfit < 1 ? actualTotalCost / (1 - targetProfit) : 0;
            var minRequiredSellingPrice = minProfit < 1 ? actualTotalCost / (1 - minProfit) : 0;
            var rawSellingPrice = adj.TargetUnitPrice != 0 ? adj.TargetUnitPrice : grandTotal;
            var sellingPrice = rawSellingPrice < minRequiredSellingPrice ? minRequiredSellingPrice : rawSellingPrice;
            var suggested = sellingPrice / (1 + clientMargin);
            var makeupGap = Math.Max(0, suggested - actualTotalCost);
            var allocated = (primeCost + shipping) - (actualPrimeCost + actualShipping);
            var auditVariance = grandTotal - sellingPrice;
            var actualProfitRate = actualTotalCost > 0 ? (sellingPrice - actualTotalCost) / sellingPrice * 100 : 0;
            var actualProfitAmount = sellingPrice - actualTotalCost;

            return new CostCalculation
            {
                RawMaterialCost = R3(rawMaterialCost),
                ScrapValue = R3(scrapValue),
                NetMaterialCost = R3(netMaterialCost),
                ProcessCosts = processCosts.Select(R3).ToList(),
                TotalProcessCost = R3(totalProcessCost),
                PrimeCost = R3(primeCost),
                SgaCost = R3(sgaCost),
                ShippingCostPerUnit = R3(shipping),
                TotalOtherExpenses = R3(sgaCost + shipping + adj.OtherAdjustment),
                GrandTotalUnitPrice = R3(grandTotal),
                ActualNetMaterialCost = R3(actualNetMaterialCost),
                ActualProcessCosts = actualProcessCosts.Select(R3).ToList(),
                ActualTotalProcessCost = R3(actualTotalProcessCost),
                ActualPrimeCost = R3(actualPrimeCost),
                ActualShippingCost = R3(actualShipping),
                ActualTotalCost = R3(actualTotalCost),
                RequiredSellingPrice = R3(requiredSellingPrice),
                MinRequiredSellingPrice = R3(minRequiredSellingPrice),
                SuggestedPurchasePriceForClient = R3(suggested),
                MakeupGapAmount = R3(makeupGap),
                ActualMarkupTotalAllocated = R3(allocated),
                AuditVariance = R3(auditVariance),
                AdjustedSellingPrice = R3(sellingPrice),
                ActualProfitRate = R3(actualProfitRate),
                ActualProfitAmount = R3(actualProfitAmount),
            };
        }

        // ─── 複数Lot ──────────────────────────────────────────────────────
        /// <summary>ベース見積に数量パターン（Lot）の値を上書きした見積を返す。出来高・段取・材料はベースのまま。</summary>
        public static CostEstimate ApplyPattern(CostEstimate baseEstimate, CostLotPattern pattern)
        {
            var e = baseEstimate.Clone();
            foreach (var proc in e.Processes)
            {
                if (!pattern.ProcessRates.TryGetValue(proc.Index, out var r) || r == null) continue;
                switch (ResolveCalcMode(proc))
                {
                    case CostCalcModes.Standard: if (r.HourlyRate.HasValue) proc.HourlyRate = r.HourlyRate.Value; break;
                    case CostCalcModes.Kg: if (r.KgPrice.HasValue) proc.KgPrice = r.KgPrice.Value; break;
                    case CostCalcModes.Lump: if (r.LumpSumPrice.HasValue) proc.LumpSumPrice = r.LumpSumPrice.Value; break;
                    case CostCalcModes.Direct: if (r.DirectProcessingCost.HasValue) proc.DirectProcessingCost = r.DirectProcessingCost.Value; break;
                }
            }
            if (pattern.BaseLotSize > 0) e.BaseLotSize = pattern.BaseLotSize;
            if (!string.IsNullOrEmpty(pattern.LotUnit)) e.LotUnit = pattern.LotUnit;
            if (pattern.FreightPerBox.HasValue) e.Logistics.FreightPerBox = pattern.FreightPerBox.Value;
            var a = e.Adjustments;
            a.TargetUnitPrice = pattern.TargetUnitPrice;
            a.TargetPriceLocked = pattern.TargetPriceLocked;
            a.SgaRatePercent = pattern.SgaRatePercent;
            if (!string.IsNullOrEmpty(pattern.SgaCalcMode)) a.SgaCalcMode = pattern.SgaCalcMode;
            a.SgaFixedAdjustment = pattern.SgaFixedAdjustment;
            a.OtherAdjustment = pattern.OtherAdjustment;
            if (pattern.ActualPurchasePrice.HasValue) a.ActualPurchasePrice = pattern.ActualPurchasePrice.Value;
            return e;
        }

        /// <summary>白紙のLot（ロット未設定、利管費率15%・外掛け）。</summary>
        public static CostLotPattern CreateBlankPattern(string label, string lotUnit = "個") => new CostLotPattern
        {
            Id = NewId("qp"),
            Label = label,
            BaseLotSize = 0,
            LotUnit = lotUnit,
            TargetUnitPrice = 0,
            SgaRatePercent = 15,
            SgaCalcMode = MarginModes.Markup,
        };

        /// <summary>ベース見積の今の単価を写したLotを作る。</summary>
        public static CostLotPattern CreatePatternFromEstimate(CostEstimate baseEstimate, string label, double lotSize)
        {
            var rates = new Dictionary<int, CostPatternRate>();
            foreach (var proc in baseEstimate.Processes.Where(p => p.HasName))
            {
                switch (ResolveCalcMode(proc))
                {
                    case CostCalcModes.Standard: rates[proc.Index] = new CostPatternRate { HourlyRate = proc.HourlyRate }; break;
                    case CostCalcModes.Kg: rates[proc.Index] = new CostPatternRate { KgPrice = proc.KgPrice }; break;
                    case CostCalcModes.Lump: rates[proc.Index] = new CostPatternRate { LumpSumPrice = proc.LumpSumPrice ?? 0 }; break;
                    case CostCalcModes.Direct: rates[proc.Index] = new CostPatternRate { DirectProcessingCost = proc.DirectProcessingCost }; break;
                }
            }
            var a = baseEstimate.Adjustments;
            return new CostLotPattern
            {
                Id = NewId("qp"),
                Label = label,
                BaseLotSize = lotSize,
                LotUnit = string.IsNullOrEmpty(baseEstimate.LotUnit) ? "個/Lot" : baseEstimate.LotUnit,
                TargetUnitPrice = a.TargetUnitPrice,
                SgaRatePercent = a.SgaRatePercent,
                SgaCalcMode = string.IsNullOrEmpty(a.SgaCalcMode) ? MarginModes.Markup : a.SgaCalcMode,
                SgaFixedAdjustment = a.SgaFixedAdjustment,
                OtherAdjustment = a.OtherAdjustment,
                ProcessRates = rates,
                FreightPerBox = baseEstimate.Logistics.FreightPerBox,
            };
        }

        internal static string NewId(string prefix) => prefix + "-" + Guid.NewGuid().ToString("N").Substring(0, 12);
    }

    public readonly struct CostProcessBreakdown
    {
        public CostProcessBreakdown(double cycle, double setup)
        {
            Cycle = cycle;
            Setup = setup;
        }

        /// <summary>サイクル費/個（ロットに依存しない）。</summary>
        public double Cycle { get; }

        /// <summary>段取費/個（ロットで逓減する）。</summary>
        public double Setup { get; }

        public double Total => Cycle + Setup;
    }

    /// <summary>計算結果（EstiCompareの CalculatedSection）。すべて小数第3位で丸め済み。</summary>
    public sealed class CostCalculation
    {
        // A. 客提示用
        public double RawMaterialCost { get; set; }
        public double ScrapValue { get; set; }
        public double NetMaterialCost { get; set; }
        public IReadOnlyList<double> ProcessCosts { get; set; } = Array.Empty<double>();
        public double TotalProcessCost { get; set; }

        /// <summary>直製造原価（材料＋加工）。</summary>
        public double PrimeCost { get; set; }

        /// <summary>利管費（固定調整を含む）。</summary>
        public double SgaCost { get; set; }

        public double ShippingCostPerUnit { get; set; }
        public double TotalOtherExpenses { get; set; }

        /// <summary>積み上げ単価（見積書の合計）。</summary>
        public double GrandTotalUnitPrice { get; set; }

        // B. 実態
        public double ActualNetMaterialCost { get; set; }
        public IReadOnlyList<double> ActualProcessCosts { get; set; } = Array.Empty<double>();
        public double ActualTotalProcessCost { get; set; }
        public double ActualPrimeCost { get; set; }
        public double ActualShippingCost { get; set; }

        /// <summary>実原価（仕入実費があればそれ＋送料）。</summary>
        public double ActualTotalCost { get; set; }

        // C. 売価と提示原価
        /// <summary>目標利益率（外掛け）を満たす売価。</summary>
        public double RequiredSellingPrice { get; set; }

        /// <summary>下限利益率（外掛け）を満たす売価。</summary>
        public double MinRequiredSellingPrice { get; set; }

        /// <summary>客先用の提示原価（決定売価を客提示用利益率・内掛けで割り戻した値）。</summary>
        public double SuggestedPurchasePriceForClient { get; set; }

        /// <summary>提示原価と実原価の差（各項目へ上乗せが必要な総額）。</summary>
        public double MakeupGapAmount { get; set; }

        /// <summary>客提示用と実態の差として、実際に各項目へ上乗せされている額。</summary>
        public double ActualMarkupTotalAllocated { get; set; }

        /// <summary>積み上げ単価 − 決定売価（0なら見積書の合計と決定売価が一致）。</summary>
        public double AuditVariance { get; set; }

        /// <summary>決定売価（目標単価。未入力なら積み上げ単価。下限売価を下回れば引き上げ）。</summary>
        public double AdjustedSellingPrice { get; set; }

        public double ActualProfitRate { get; set; }
        public double ActualProfitAmount { get; set; }
    }
}
