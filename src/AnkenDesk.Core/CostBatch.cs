using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AnkenDesk.Core
{
    /// <summary>複数品番同時比較（EstiCompareの BatchCompareSheet）の操作。画面に依存しない部分。</summary>
    public static class CostBatch
    {
        /// <summary>品番の上限。</summary>
        public const int MaxParts = 10;

        public static CostBatchPart NewBlankPart(DateTime today) => new CostBatchPart
        {
            Id = CostCalculator.NewId("bp"),
            Estimate = CostEstimate.CreateEmpty(today),
        };

        public static CostBatchPart PartFrom(CostEstimate est, double? oldUnitPrice, string? sourceScenarioId) => new CostBatchPart
        {
            Id = CostCalculator.NewId("bp"),
            Estimate = est.Clone(),
            OldUnitPrice = oldUnitPrice > 0 ? oldUnitPrice : null,
            SourceScenarioId = sourceScenarioId,
        };

        /// <summary>全品番の工程名（出てきた順・重複なし）。</summary>
        public static IReadOnlyList<string> ProcessNames(IEnumerable<CostBatchPart> parts)
        {
            var names = new List<string>();
            foreach (var pt in parts)
                foreach (var p in pt.Estimate.Processes)
                {
                    var n = (p.ProcessName ?? "").Trim();
                    if (n.Length > 0 && !names.Contains(n)) names.Add(n);
                }
            return names;
        }

        /// <summary>1品番に工程を足す（既にあれば何もしない。空き行があればそこへ、無ければ末尾）。</summary>
        public static CostEstimate AddProcess(CostEstimate est, string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0 || est.Processes.Any(p => p.ProcessName.Trim() == name)) return est;
            var result = est.Clone();
            var slot = result.Processes.FirstOrDefault(p => !p.HasName);
            if (slot != null) slot.ProcessName = name;
            else result.Processes.Add(CostProcessRow.Blank(result.Processes.Count + 1, name));
            return result;
        }

        /// <summary>全品番に工程を足す。</summary>
        public static List<CostBatchPart> AddProcessToAll(IEnumerable<CostBatchPart> parts, string name) =>
            parts.Select(pt => WithEstimate(pt, AddProcess(pt.Estimate, name))).ToList();

        /// <summary>全品番からその工程を消す（行は残し、名前と単価を空にする）。</summary>
        public static List<CostBatchPart> RemoveProcessFromAll(IEnumerable<CostBatchPart> parts, string name) =>
            parts.Select(pt =>
            {
                var e = pt.Estimate.Clone();
                foreach (var p in e.Processes.Where(p => p.ProcessName.Trim() == name))
                {
                    p.ProcessName = "";
                    p.HourlyRate = 0;
                    p.TotalHours = 0;
                    p.YieldPerHour = 0;
                    p.KgPrice = 0;
                    p.LumpSumPrice = 0;
                    p.DirectProcessingCost = 0;
                    p.CalcMode = null;
                }
                return WithEstimate(pt, e);
            }).ToList();

        /// <summary>同じ材質で建値の違う品番があるか（小数2桁で比較）。材質名が空なら false。</summary>
        public static bool MaterialPriceDiffers(IReadOnlyList<CostBatchPart> parts, CostBatchPart part)
        {
            var k = part.Estimate.Material.MaterialName.Trim();
            if (k.Length == 0) return false;
            var price = CostCalculator.Round2(part.Estimate.Material.BasePricePerKg);
            return parts.Any(o => o.Id != part.Id && o.Estimate.Material.MaterialName.Trim() == k && CostCalculator.Round2(o.Estimate.Material.BasePricePerKg) != price);
        }

        /// <summary>材質ごとに、最初の品番の建値へ揃える（異材質は揃えない）。</summary>
        public static List<CostBatchPart> AlignMaterialPrice(IReadOnlyList<CostBatchPart> parts)
        {
            if (parts.Count < 2) return parts.ToList();
            var refByMat = new Dictionary<string, double>();
            foreach (var pt in parts)
            {
                var k = pt.Estimate.Material.MaterialName.Trim();
                if (k.Length > 0 && !refByMat.ContainsKey(k)) refByMat[k] = pt.Estimate.Material.BasePricePerKg;
            }
            return parts.Select(pt =>
            {
                var k = pt.Estimate.Material.MaterialName.Trim();
                if (k.Length == 0 || !refByMat.TryGetValue(k, out var r) || pt.Estimate.Material.BasePricePerKg == r) return pt;
                var e = pt.Estimate.Clone();
                e.Material.BasePricePerKg = r;
                return WithEstimate(pt, e);
            }).ToList();
        }

        /// <summary>先頭の品番の利管費率と方式に揃える。</summary>
        public static List<CostBatchPart> AlignSga(IReadOnlyList<CostBatchPart> parts)
        {
            if (parts.Count < 2) return parts.ToList();
            var rate = parts[0].Estimate.Adjustments.SgaRatePercent;
            var mode = parts[0].Estimate.Adjustments.Mode;
            return parts.Select((pt, i) =>
            {
                if (i == 0) return pt;
                var e = pt.Estimate.Clone();
                e.Adjustments.SgaRatePercent = rate;
                e.Adjustments.SgaCalcMode = mode;
                return WithEstimate(pt, e);
            }).ToList();
        }

        /// <summary>その工程を持つ最初の品番の、方式・賃率・出来高・段取・単価に揃える。</summary>
        public static List<CostBatchPart> AlignProcessRate(IReadOnlyList<CostBatchPart> parts, string name)
        {
            var present = parts.Where(pt => pt.Estimate.Processes.Any(p => p.ProcessName.Trim() == name)).ToList();
            if (present.Count < 2) return parts.ToList();
            var r = present[0].Estimate.Processes.First(p => p.ProcessName.Trim() == name);
            return parts.Select(pt =>
            {
                if (pt.Id == present[0].Id || !pt.Estimate.Processes.Any(p => p.ProcessName.Trim() == name)) return pt;
                var e = pt.Estimate.Clone();
                foreach (var p in e.Processes.Where(p => p.ProcessName.Trim() == name))
                {
                    p.CalcMode = r.CalcMode;
                    p.HourlyRate = r.HourlyRate;
                    p.YieldPerHour = r.YieldPerHour;
                    p.TotalHours = r.TotalHours;
                    p.KgPrice = r.KgPrice;
                    p.LumpSumPrice = r.LumpSumPrice;
                    p.DirectProcessingCost = r.DirectProcessingCost;
                }
                return WithEstimate(pt, e);
            }).ToList();
        }

        /// <summary>その工程を持つ品番の間で、方式か単価が違うか。</summary>
        public static bool ProcessRateDiffers(IEnumerable<CostBatchPart> parts, string name)
        {
            var keys = parts.Select(pt => pt.Estimate.Processes.FirstOrDefault(p => p.ProcessName.Trim() == name))
                .Where(p => p != null)
                .Select(p =>
                {
                    var m = CostCalculator.ResolveCalcMode(p!);
                    var v = m == CostCalcModes.Kg ? p!.KgPrice : m == CostCalcModes.Lump ? p!.LumpSumPrice ?? 0 : m == CostCalcModes.Direct ? p!.DirectProcessingCost : p!.HourlyRate;
                    return m + ":" + CostCalculator.Round2(v).ToString("R", CultureInfo.InvariantCulture);
                }).ToList();
            return keys.Count >= 2 && keys.Distinct().Count() > 1;
        }

        /// <summary>品番の間で利管費の率か方式が違うか（外15%と内15%は別物）。</summary>
        public static bool SgaDiffers(IReadOnlyList<CostBatchPart> parts) =>
            parts.Count >= 2 && parts.Select(pt => pt.Estimate.Adjustments.Mode + ":" + CostCalculator.Round2(pt.Estimate.Adjustments.SgaRatePercent).ToString("R", CultureInfo.InvariantCulture)).Distinct().Count() > 1;

        /// <summary>工程名ごとの客提示加工費（同名が複数行あれば合計）。</summary>
        public static IReadOnlyDictionary<string, double> CostByName(CostEstimate est, CostCalculation calc)
        {
            var d = new Dictionary<string, double>();
            for (var i = 0; i < est.Processes.Count; i++)
            {
                var n = est.Processes[i].ProcessName.Trim();
                if (n.Length == 0) continue;
                d.TryGetValue(n, out var cur);
                d[n] = cur + (i < calc.ProcessCosts.Count ? calc.ProcessCosts[i] : 0);
            }
            return d;
        }

        /// <summary>全品番を一発整合する。目標単価が無い品番は変えず、残差は NaN。</summary>
        public static List<(CostBatchPart Part, double Residual)> ReconcileAll(IEnumerable<CostBatchPart> parts) =>
            parts.Select(pt =>
            {
                if (pt.Estimate.Adjustments.TargetUnitPrice <= 0) return (pt, double.NaN);
                var (e, residual) = CostReconcile.ReconcilePart(pt.Estimate);
                return (WithEstimate(pt, e), residual);
            }).ToList();

        private static CostBatchPart WithEstimate(CostBatchPart pt, CostEstimate e)
        {
            var copy = pt.Clone();
            copy.Estimate = e;
            return copy;
        }
    }

    /// <summary>複数Lot見積（EstiCompareの MultiPatternSheet）の操作。</summary>
    public static class CostMultiLot
    {
        /// <summary>Lotの上限。</summary>
        public const int MaxPatterns = 20;

        /// <summary>基準価格にするLot（ロットが最小のもの）。無ければ null。</summary>
        public static CostLotPattern? ReferencePattern(IReadOnlyList<CostLotPattern> patterns)
        {
            if (patterns.Count == 0) return null;
            var r = patterns[0];
            foreach (var p in patterns) if (p.BaseLotSize < r.BaseLotSize) r = p;
            return r;
        }

        /// <summary>実態利益率（内掛け）：Lotの仕入実費（無ければ実原価）と積み上げ単価から。</summary>
        public static double? ActualMargin(CostLotPattern pattern, CostCalculation calc)
        {
            var cost = pattern.ActualPurchasePrice > 0 ? pattern.ActualPurchasePrice!.Value : calc.ActualTotalCost;
            var sell = calc.GrandTotalUnitPrice;
            return cost > 0 && sell > 0 ? CostCalculator.RateFromCostSell(cost, sell, MarginModes.Margin) : (double?)null;
        }

        /// <summary>帳尻利管費率：直製造原価を原価、(目標 − 送料 − 調整 − 固定調整) を売価として、Lotの方式で求める。</summary>
        public static double? ReconcileRate(CostEstimate baseEstimate, CostLotPattern pattern, CostCalculation calc)
        {
            var sell = pattern.TargetUnitPrice;
            if (sell <= 0 || calc.PrimeCost <= 0) return null;
            var b = sell - calc.ShippingCostPerUnit - pattern.OtherAdjustment - pattern.SgaFixedAdjustment;
            if (b <= 0) return null;
            var mode = !string.IsNullOrEmpty(pattern.SgaCalcMode) ? pattern.SgaCalcMode : baseEstimate.Adjustments.SgaCalcMode;
            return CostCalculator.RateFromCostSell(calc.PrimeCost, b, MarginModes.Normalize(mode));
        }

        /// <summary>Lotの工程単価を1つ書き換える（そのLotの方式の項目だけ）。</summary>
        public static CostLotPattern SetRate(CostLotPattern pattern, int processIndex, string mode, double value)
        {
            var copy = pattern.Clone();
            var r = new CostPatternRate();
            switch (mode)
            {
                case CostCalcModes.Kg: r.KgPrice = value; break;
                case CostCalcModes.Lump: r.LumpSumPrice = value; break;
                case CostCalcModes.Direct: r.DirectProcessingCost = value; break;
                default: r.HourlyRate = value; break;
            }
            copy.ProcessRates[processIndex] = r;
            return copy;
        }
    }
}
