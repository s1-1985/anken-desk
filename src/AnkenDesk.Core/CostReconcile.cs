using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AnkenDesk.Core
{
    /// <summary>
    /// EstiCompare の「目標売値に合わせる」「自動補正（一発整合）」を移植した処理。AIを使う補正は移植していない。
    /// 出来高・段取（生産前提）は変えず、客提示用の賃率・単価と利管費率だけを動かす。賃率は100円単位。
    /// </summary>
    public static class CostReconcile
    {
        /// <summary>利管費率の健全範囲の下限（%）。</summary>
        public const double SgaMin = 5;

        /// <summary>利管費率の健全範囲の上限（%）。</summary>
        public const double SgaMax = 25;

        /// <summary>
        /// 目標売値から逆算した利管費率を返す（EstiCompareの「目標売値に合わせる」）。
        /// 利管費率 = 方式どおりの率(直製造原価, 目標売値 − 送料 − 調整)。小数2桁。
        /// </summary>
        public static CostResult<double> FitToSellPrice(CostEstimate est)
        {
            var calc = CostCalculator.Calculate(est);
            var target = est.Adjustments.TargetUnitPrice;
            if (target <= 0) return CostResult<double>.Fail("先に目標売値を入力してください。");
            var prime = calc.PrimeCost;
            if (prime <= 0) return CostResult<double>.Fail("材料費・加工費を先に入力してください。");
            var b = target - calc.ShippingCostPerUnit - est.Adjustments.OtherAdjustment;
            if (b <= prime * 0.01) return CostResult<double>.Fail("目標売値が積み上げコストより低すぎます。");
            var rate = CostCalculator.RateFromCostSell(prime, b, est.Adjustments.Mode);
            if (rate < 0)
                return CostResult<double>.Fail("目標売値が積み上げコスト(¥" + prime.ToString("F0", CultureInfo.InvariantCulture) + ")を下回るため設定できません。");
            return CostResult<double>.Ok(CostCalculator.Fixed2(rate));
        }

        /// <summary>FitToSellPrice の結果を見積へ反映した複製を返す。失敗時は null と理由。</summary>
        public static CostResult<CostEstimate> ApplyFitToSellPrice(CostEstimate est)
        {
            var r = FitToSellPrice(est);
            if (!r.Success) return CostResult<CostEstimate>.Fail(r.Error!);
            var copy = est.Clone();
            copy.Adjustments.SgaRatePercent = r.Value;
            return CostResult<CostEstimate>.Ok(copy);
        }

        /// <summary>
        /// 自動補正（新旧比較の一発整合）。
        /// 旧単価：現行売価を固定し、賃率と利管費率を合わせる。
        /// 新単価・単価ロック：目標単価を固定する。
        /// 新単価・ロックなし：目標単価が空なら目標利益率の売価、下限利益率を下回れば下限売価へ引き上げる。
        /// 1円未満の残差は利管費固定調整で消し込む。
        /// </summary>
        public static CostReconcileResult AutoReconcile(CostEstimate target, bool isNew)
        {
            var calc = CostCalculator.Calculate(target);
            var adj0 = target.Adjustments;
            var locked = isNew && adj0.TargetPriceLocked;
            var targetUnitPrice = adj0.TargetUnitPrice;
            var reconciled = targetUnitPrice;
            var messages = new List<string>();
            var raisedToMinimum = false;

            if (!isNew)
            {
                if (targetUnitPrice <= 0) return CostReconcileResult.Fail("先に現行売価を入力してください。");
            }
            else if (locked)
            {
                if (targetUnitPrice <= 0) return CostReconcileResult.Fail("先に目標単価を入力してください。");
            }
            else
            {
                var minPct = adj0.MinProfitRate ?? 0;
                var targetPct = adj0.TargetProfitRate;
                var cost = calc.ActualTotalCost;
                var minReq = minPct < 100 ? cost / (1 - minPct / 100) : cost * 100;
                var targetReq = targetPct < 100 ? cost / (1 - targetPct / 100) : cost * 100;
                if (targetUnitPrice <= 0)
                {
                    reconciled = CostCalculator.JsRound(targetReq);
                }
                else if (minPct > 0 && targetUnitPrice < minReq)
                {
                    reconciled = Math.Ceiling(minReq);
                    raisedToMinimum = true;
                    messages.Add("【下限利益率アラート】\n決定単価が下限利益率(" + Num(minPct) + "%)を維持できる最低単価 (¥" + F2(minReq)
                        + ") を下回っているため、¥" + F2(reconciled) + " に自動引き上げします。");
                }
            }

            var result = target.Clone();
            var adj = result.Adjustments;
            if (isNew) adj.TargetUnitPrice = reconciled;
            var shipping = calc.ShippingCostPerUnit;
            var other = adj0.OtherAdjustment;
            var sgaFixed = adj0.SgaFixedAdjustment;
            var y = reconciled - shipping - other - sgaFixed;
            if (y <= 0) return CostReconcileResult.Fail("目標単価が低すぎるため、加工費の自動調整ができません。");
            if (!target.Processes.Any(p => p.HasName)) return CostReconcileResult.Fail("加工費の自動調整対象となる工程が見つかりません。");

            var lotSize = target.BaseLotSize != 0 ? target.BaseLotSize : 1;
            var procs = target.Processes;
            var hoursList = procs.Select(p =>
            {
                if (!p.HasName || CostCalculator.ResolveCalcMode(p) != CostCalcModes.Standard) return 0d;
                return (p.YieldPerHour > 0 ? 1 / p.YieldPerHour : 0) + (lotSize > 0 ? p.TotalHours / lotSize : 0);
            }).ToList();

            double lockedClientCost = 0, currentStd = 0, nonStd = 0;
            for (var i = 0; i < procs.Count; i++)
            {
                var p = procs[i];
                if (!p.HasName) continue;
                var cost = i < calc.ProcessCosts.Count ? calc.ProcessCosts[i] : 0;
                if (p.Locked) { lockedClientCost += cost; continue; }
                if (CostCalculator.ResolveCalcMode(p) == CostCalcModes.Standard)
                    currentStd += hoursList[i] * (p.ActualHourlyRate ?? p.HourlyRate);
                else
                    nonStd += cost;
            }

            var sgaMode = adj0.Mode;
            var sgaMax = Math.Min(SgaMax, (adj0.MaxProfitRate ?? 0) != 0 ? adj0.MaxProfitRate!.Value : SgaMax);
            var finalSga = Clamp(adj0.SgaRatePercent != 0 ? adj0.SgaRatePercent : 15, SgaMin, sgaMax);
            var materialCost = calc.NetMaterialCost;
            var targetPrime = CostCalculator.CostFromSell(y, finalSga, sgaMode);
            var totalCurrent = currentStd + nonStd;
            var targetProc = Math.Max(0, targetPrime - materialCost - lockedClientCost);
            if (totalCurrent > 0)
            {
                var mult = Math.Max(0.1, targetProc / totalCurrent);
                foreach (var p in result.Processes)
                {
                    if (!p.HasName || p.Locked) continue;
                    switch (CostCalculator.ResolveCalcMode(p))
                    {
                        case CostCalcModes.Standard:
                            p.HourlyRate = Math.Max(1000, CostCalculator.Round100((p.ActualHourlyRate ?? p.HourlyRate) * mult));
                            break;
                        case CostCalcModes.Direct:
                            p.DirectProcessingCost = CostCalculator.Fixed2((p.ActualDirectProcessingCost ?? p.DirectProcessingCost) * mult);
                            break;
                        case CostCalcModes.Kg:
                            p.KgPrice = CostCalculator.Fixed2((p.ActualKgPrice ?? p.KgPrice) * mult);
                            break;
                        case CostCalcModes.Lump:
                            p.LumpSumPrice = CostCalculator.Fixed2((p.ActualLumpSumPrice ?? p.LumpSumPrice ?? 0) * mult);
                            break;
                    }
                }
            }

            var tempPrime = materialCost;
            for (var i = 0; i < result.Processes.Count; i++)
            {
                var p = result.Processes[i];
                if (!p.HasName) continue;
                switch (CostCalculator.ResolveCalcMode(p))
                {
                    case CostCalcModes.Direct: tempPrime += p.DirectProcessingCost; break;
                    case CostCalcModes.Kg: tempPrime += target.FinishedWeightG > 0 ? target.FinishedWeightG / 1000 * p.KgPrice : 0; break;
                    case CostCalcModes.Lump: tempPrime += lotSize > 0 ? (p.LumpSumPrice ?? 0) / lotSize : 0; break;
                    default: tempPrime += hoursList[i] * p.HourlyRate; break;
                }
            }

            var clamped = false;
            var priceRaisedForSga = false;
            if (tempPrime > 0)
            {
                var rawSga = CostCalculator.Round2(CostCalculator.RateFromCostSell(tempPrime, y, sgaMode));
                if (rawSga < SgaMin)
                {
                    if (isNew && !locked)
                    {
                        var requiredY = CostCalculator.SellFromCost(tempPrime, SgaMin, sgaMode);
                        var raised = Math.Ceiling(requiredY + (reconciled - y));
                        reconciled = raised;
                        adj.TargetUnitPrice = raised;
                        priceRaisedForSga = true;
                        var adjustedY = raised - shipping - other - sgaFixed;
                        finalSga = Clamp(CostCalculator.Round2(CostCalculator.RateFromCostSell(tempPrime, adjustedY, sgaMode)), SgaMin, sgaMax);
                    }
                    else
                    {
                        finalSga = SgaMin;
                        clamped = true;
                    }
                }
                else if (rawSga > sgaMax)
                {
                    finalSga = sgaMax;
                    clamped = true;
                }
                else
                {
                    finalSga = Clamp(rawSga, SgaMin, sgaMax);
                }
            }
            adj.SgaRatePercent = finalSga;

            var finalSgaCost = sgaMode == MarginModes.Markup
                ? (finalSga < 100 ? tempPrime * (finalSga / 100) / (1 - finalSga / 100) : 0)
                : tempPrime * (finalSga / 100);
            var finalGrand = tempPrime + finalSgaCost + sgaFixed + shipping + other;
            var residual = finalGrand - reconciled;
            if (Math.Abs(residual) < 1)
                adj.SgaFixedAdjustment = CostCalculator.Round2(sgaFixed - residual);

            if (clamped && Math.Abs(residual) >= 1)
            {
                messages.Add("【辻褄を合わせきれませんでした】\n利管費率を健全範囲(" + Num(SgaMin) + "〜" + Num(sgaMax) + "%)に収めると、積み上げ単価が目標単価から "
                    + (residual > 0 ? "+" : "") + F2(residual) + "円 ずれます。\n\n"
                    + "これは賃率の調整だけでは辻褄が合わないサインです。出来高(個/h)や段取時間(h)など生産前提の見直し（新旧同時）を検討してください。");
            }

            return new CostReconcileResult(result, null, messages, residual, clamped && Math.Abs(residual) >= 1, raisedToMinimum, priceRaisedForSga);
        }

        /// <summary>
        /// 複数Lot見積の1つのLotを、そのLotの目標単価に合わせる（EstiCompareの reconcilePattern）。
        /// Lotの単価だけを比例調整し、利管費率で合わせ、1円未満は利管費固定調整で消し込む。
        /// </summary>
        public static (CostLotPattern Pattern, double Residual) ReconcilePattern(CostEstimate baseEstimate, CostLotPattern pattern)
        {
            var merged = CostCalculator.ApplyPattern(baseEstimate, pattern);
            var calc = CostCalculator.Calculate(merged);
            var target = pattern.TargetUnitPrice;
            if (target <= 0) return (pattern, 0);

            var sgaMode = MarginModes.Normalize(!string.IsNullOrEmpty(pattern.SgaCalcMode) ? pattern.SgaCalcMode : baseEstimate.Adjustments.SgaCalcMode);
            var sgaFixed = pattern.SgaFixedAdjustment;
            var y = target - calc.ShippingCostPerUnit - pattern.OtherAdjustment - sgaFixed;
            if (y <= 0) return (pattern, calc.GrandTotalUnitPrice - target);

            var sga = Clamp(pattern.SgaRatePercent != 0 ? pattern.SgaRatePercent : 15, SgaMin, SgaMax);
            var targetProc = Math.Max(0, CostCalculator.CostFromSell(y, sga, sgaMode) - calc.NetMaterialCost);
            var currentProc = calc.TotalProcessCost;

            var newRates = pattern.ProcessRates.ToDictionary(kv => kv.Key, kv => kv.Value.Clone());
            if (currentProc > 0 && targetProc > 0)
            {
                var mult = Math.Max(0.1, targetProc / currentProc);
                foreach (var proc in baseEstimate.Processes.Where(p => p.HasName))
                {
                    pattern.ProcessRates.TryGetValue(proc.Index, out var cur);
                    cur ??= new CostPatternRate();
                    switch (CostCalculator.ResolveCalcMode(proc))
                    {
                        case CostCalcModes.Standard:
                            newRates[proc.Index] = new CostPatternRate { HourlyRate = Math.Max(1000, CostCalculator.Round100((cur.HourlyRate ?? proc.HourlyRate) * mult)) };
                            break;
                        case CostCalcModes.Kg:
                            newRates[proc.Index] = new CostPatternRate { KgPrice = CostCalculator.Fixed2((cur.KgPrice ?? proc.KgPrice) * mult) };
                            break;
                        case CostCalcModes.Lump:
                            newRates[proc.Index] = new CostPatternRate { LumpSumPrice = CostCalculator.Fixed2((cur.LumpSumPrice ?? proc.LumpSumPrice ?? 0) * mult) };
                            break;
                        case CostCalcModes.Direct:
                            newRates[proc.Index] = new CostPatternRate { DirectProcessingCost = CostCalculator.Fixed2((cur.DirectProcessingCost ?? proc.DirectProcessingCost) * mult) };
                            break;
                    }
                }
            }

            var tentative = pattern.Clone();
            tentative.ProcessRates = newRates;
            tentative.SgaRatePercent = sga;
            var recalc = CostCalculator.Calculate(CostCalculator.ApplyPattern(baseEstimate, tentative));
            if (recalc.PrimeCost > 0)
                sga = Clamp(CostCalculator.Round2(CostCalculator.RateFromCostSell(recalc.PrimeCost, y, sgaMode)), SgaMin, SgaMax);

            var final = pattern.Clone();
            final.ProcessRates = newRates.ToDictionary(kv => kv.Key, kv => kv.Value.Clone());
            final.SgaRatePercent = sga;
            var residual = CostCalculator.Calculate(CostCalculator.ApplyPattern(baseEstimate, final)).GrandTotalUnitPrice - target;
            if (Math.Abs(residual) > 0 && Math.Abs(residual) < 1)
            {
                final.SgaFixedAdjustment = CostCalculator.Round2(sgaFixed - residual);
                residual = CostCalculator.Calculate(CostCalculator.ApplyPattern(baseEstimate, final)).GrandTotalUnitPrice - target;
            }
            return (final, residual);
        }

        /// <summary>
        /// 複数品番比較の1品番を、その目標単価に合わせる（EstiCompareの reconcilePart）。
        /// 目標単価が無い品番は残差 NaN を返し、変更しない。
        /// </summary>
        public static (CostEstimate Estimate, double Residual) ReconcilePart(CostEstimate est)
        {
            var calc = CostCalculator.Calculate(est);
            var target = est.Adjustments.TargetUnitPrice;
            if (target <= 0) return (est, double.NaN);
            var mode = est.Adjustments.Mode;
            var sgaFixed = est.Adjustments.SgaFixedAdjustment;
            var y = target - calc.ShippingCostPerUnit - est.Adjustments.OtherAdjustment - sgaFixed;
            if (y <= 0) return (est, calc.GrandTotalUnitPrice - target);

            var sga = Clamp(est.Adjustments.SgaRatePercent != 0 ? est.Adjustments.SgaRatePercent : 15, SgaMin, SgaMax);
            var targetProc = Math.Max(0, CostCalculator.CostFromSell(y, sga, mode) - calc.NetMaterialCost);
            var currentProc = calc.TotalProcessCost;

            var work = est.Clone();
            if (currentProc > 0 && targetProc > 0)
            {
                var mult = Math.Max(0.1, targetProc / currentProc);
                foreach (var p in work.Processes.Where(p => p.HasName))
                {
                    switch (CostCalculator.ResolveCalcMode(p))
                    {
                        case CostCalcModes.Standard:
                            var r = CostCalculator.Round100(p.HourlyRate * mult);
                            if (r < 1000 && p.HourlyRate > 0) r = 1000;
                            p.HourlyRate = r;
                            break;
                        case CostCalcModes.Kg: p.KgPrice = CostCalculator.Fixed2(p.KgPrice * mult); break;
                        case CostCalcModes.Lump: p.LumpSumPrice = CostCalculator.Fixed2((p.LumpSumPrice ?? 0) * mult); break;
                        case CostCalcModes.Direct: p.DirectProcessingCost = CostCalculator.Fixed2(p.DirectProcessingCost * mult); break;
                    }
                }
            }
            var recalc = CostCalculator.Calculate(work);
            if (recalc.PrimeCost > 0)
                sga = Clamp(CostCalculator.Round2(CostCalculator.RateFromCostSell(recalc.PrimeCost, y, mode)), SgaMin, SgaMax);
            work.Adjustments.SgaRatePercent = sga;
            var residual = CostCalculator.Calculate(work).GrandTotalUnitPrice - target;
            if (Math.Abs(residual) > 0 && Math.Abs(residual) < 1)
            {
                work.Adjustments.SgaFixedAdjustment = CostCalculator.Round2(sgaFixed - residual);
                residual = CostCalculator.Calculate(work).GrandTotalUnitPrice - target;
            }
            return (work, residual);
        }

        private static double Clamp(double v, double min, double max) => Math.Min(max, Math.Max(min, v));

        internal static string F2(double v) => v.ToString("F2", CultureInfo.InvariantCulture);

        internal static string Num(double v) => v.ToString("0.############", CultureInfo.InvariantCulture);
    }

    public sealed class CostResult<T>
    {
        private CostResult(bool success, T value, string? error)
        {
            Success = success;
            Value = value;
            Error = error;
        }

        public bool Success { get; }
        public T Value { get; }
        public string? Error { get; }

        public static CostResult<T> Ok(T value) => new CostResult<T>(true, value, null);

        public static CostResult<T> Fail(string error) => new CostResult<T>(false, default!, error);
    }

    public sealed class CostReconcileResult
    {
        internal CostReconcileResult(CostEstimate? estimate, string? error, IReadOnlyList<string> messages, double residual,
            bool unresolved, bool raisedToMinimum, bool raisedForSga)
        {
            Estimate = estimate;
            Error = error;
            Messages = messages;
            Residual = residual;
            Unresolved = unresolved;
            RaisedToMinimum = raisedToMinimum;
            RaisedForSga = raisedForSga;
        }

        /// <summary>補正後の見積（複製）。失敗時は null。</summary>
        public CostEstimate? Estimate { get; }

        /// <summary>補正できなかった理由。成功時は null。</summary>
        public string? Error { get; }

        public bool Success => Estimate != null;

        /// <summary>画面に出す注意（下限利益率への引き上げ、合わせきれなかった残差）。</summary>
        public IReadOnlyList<string> Messages { get; }

        /// <summary>補正後の積み上げ単価 − 目標単価（固定調整で消し込む前）。</summary>
        public double Residual { get; }

        /// <summary>利管費率を健全範囲に収めたため、1円以上の差が残った。</summary>
        public bool Unresolved { get; }

        /// <summary>下限利益率を満たすよう目標単価を引き上げた。</summary>
        public bool RaisedToMinimum { get; }

        /// <summary>利管費率の下限を確保するため目標単価を引き上げた。</summary>
        public bool RaisedForSga { get; }

        internal static CostReconcileResult Fail(string error) =>
            new CostReconcileResult(null, error, Array.Empty<string>(), 0, false, false, false);
    }
}
