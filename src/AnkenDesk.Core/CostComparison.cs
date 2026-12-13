using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AnkenDesk.Core
{
    /// <summary>新旧比較の片側（旧単価・新単価）の指標。EstiCompare の App.tsx の派生値を移植。率は%、該当なしは null。</summary>
    public sealed class CostSideMetrics
    {
        public CostSideMetrics(CostEstimate est, CostCalculation calc)
        {
            Calculation = calc;
            var adj = est.Adjustments;
            Purchase = adj.ActualPurchasePrice > 0 ? adj.ActualPurchasePrice : calc.ActualTotalCost;
            Sell = adj.TargetUnitPrice;
            var hasPair = Sell > 0 && Purchase > 0;
            Markup = hasPair ? CostCalculator.RateFromCostSell(Purchase, Sell, MarginModes.Markup) : (double?)null;
            Margin = hasPair ? CostCalculator.RateFromCostSell(Purchase, Sell, MarginModes.Margin) : (double?)null;
            GrossPerUnit = hasPair ? Sell - Purchase : (double?)null;

            var grand = calc.GrandTotalUnitPrice;
            var hasGrand = Sell > 0 && grand > 0;
            GapToTarget = hasGrand ? grand - Sell : (double?)null;
            CalcMarkup = hasGrand ? CostCalculator.RateFromCostSell(grand, Sell, MarginModes.Markup) : (double?)null;
            CalcMargin = hasGrand ? CostCalculator.RateFromCostSell(grand, Sell, MarginModes.Margin) : (double?)null;

            var rates = ReconcileRates(calc.PrimeCost, Sell, calc.ShippingCostPerUnit, adj.OtherAdjustment);
            ReconcileMargin = rates.Margin;
            ReconcileMarkup = rates.Markup;

            PrimeCostMargin = Sell > 0 && calc.PrimeCost > 0 ? CostCalculator.RateFromCostSell(calc.PrimeCost, Sell, MarginModes.Margin) : (double?)null;

            FictionalTarget = calc.SuggestedPurchasePriceForClient > 0 && adj.TargetProfitMarginOff > 0 ? calc.SuggestedPurchasePriceForClient : Sell;
            FictionalProgress = FictionalTarget > 0 ? grand / FictionalTarget * 100 : (double?)null;

            StackPrice = calc.PrimeCost + calc.ShippingCostPerUnit;

            var embeddedBase = grand - calc.ShippingCostPerUnit - adj.OtherAdjustment;
            EmbeddedSgaRate = embeddedBase > 0 && calc.PrimeCost > 0 ? CostCalculator.RateFromCostSell(calc.PrimeCost, embeddedBase, adj.Mode) : (double?)null;

            ActualMarkupRate = Purchase > 0 && grand > 0 ? CostCalculator.RateFromCostSell(Purchase, grand, MarginModes.Markup) : (double?)null;

            var sga = adj.SgaRatePercent;
            SgaWarning = sga > 0 && (sga < 5 || sga > 30);

            InternalMarkup = adj.TargetProfitRate;
            InternalMargin = InternalMarkup > 0 ? CostCalculator.ConvertRate(InternalMarkup, MarginModes.Markup) : (double?)null;
            ClientMarginOff = adj.TargetProfitMarginOff;
            ClientMarkupOff = ClientMarginOff > 0
                ? Math.Round(CostCalculator.ConvertRate(ClientMarginOff, MarginModes.Margin), 4, MidpointRounding.AwayFromZero)
                : (double?)null;
        }

        public CostCalculation Calculation { get; }

        /// <summary>仕入実費（入力があればそれ、無ければ実原価）。</summary>
        public double Purchase { get; }

        /// <summary>売値（目標単価）。</summary>
        public double Sell { get; }

        /// <summary>仕入→売値の外掛け利益率。</summary>
        public double? Markup { get; }

        /// <summary>仕入→売値の内掛け利益率。</summary>
        public double? Margin { get; }

        public double? GrossPerUnit { get; }

        /// <summary>積み上げ単価 − 目標単価（マイナスは積み上げが足りない）。</summary>
        public double? GapToTarget { get; }

        public double? CalcMarkup { get; }
        public double? CalcMargin { get; }

        /// <summary>帳尻利管費率（内掛け）：目標単価に合わせるのに必要な利管費率。</summary>
        public double? ReconcileMargin { get; }

        /// <summary>帳尻利管費率（外掛け）。</summary>
        public double? ReconcileMarkup { get; }

        /// <summary>直製造原価を仕入とみなしたときの内掛け率。</summary>
        public double? PrimeCostMargin { get; }

        /// <summary>提示原価の目標（客提示用利益率があれば提示原価、無ければ売値）。</summary>
        public double FictionalTarget { get; }

        /// <summary>積み上げ単価の、提示原価目標に対する達成度（%）。</summary>
        public double? FictionalProgress { get; }

        /// <summary>直製造原価＋送料（利管費抜き）。</summary>
        public double StackPrice { get; }

        /// <summary>見積書の積み上げに実際に含まれている利管費率（選択中の方式）。</summary>
        public double? EmbeddedSgaRate { get; }

        /// <summary>実態利益率（仕入実費→積み上げ単価の外掛け）。</summary>
        public double? ActualMarkupRate { get; }

        /// <summary>利管費率が不自然（0%超かつ5%未満、または30%超）。</summary>
        public bool SgaWarning { get; }

        /// <summary>社内の目標利益率（外掛け）。</summary>
        public double InternalMarkup { get; }

        /// <summary>社内の目標利益率を内掛けに換算した値。</summary>
        public double? InternalMargin { get; }

        /// <summary>客提示用利益率（内掛け）。</summary>
        public double ClientMarginOff { get; }

        /// <summary>客提示用利益率を外掛けに換算した値（小数4桁）。</summary>
        public double? ClientMarkupOff { get; }

        /// <summary>帳尻利管費率。原価＝直製造原価、売価＝売値 − 送料 − 調整。</summary>
        public static (double? Margin, double? Markup) ReconcileRates(double primeCost, double sell, double shipping, double other)
        {
            if (primeCost <= 0 || sell <= 0) return (null, null);
            var b = sell - shipping - other;
            if (b <= 0) return (null, null);
            return (CostCalculator.RateFromCostSell(primeCost, b, MarginModes.Margin), CostCalculator.RateFromCostSell(primeCost, b, MarginModes.Markup));
        }
    }

    /// <summary>新旧比較の指標一式。</summary>
    public sealed class CostComparisonMetrics
    {
        /// <summary>売値フロアの外掛け利益率（%）。</summary>
        public const double SellFloorMarkup = 25;

        public CostComparisonMetrics(CostEstimate oldEstimate, CostEstimate newEstimate)
        {
            Old = new CostSideMetrics(oldEstimate, CostCalculator.Calculate(oldEstimate));
            New = new CostSideMetrics(newEstimate, CostCalculator.Calculate(newEstimate));
            PurchaseRatio = Old.Purchase > 0 && New.Purchase > 0 ? New.Purchase / Old.Purchase * 100 : (double?)null;
            SellRatio = Old.Sell > 0 && New.Sell > 0 ? New.Sell / Old.Sell * 100 : (double?)null;
            PurchaseDiff = New.Purchase - Old.Purchase;
            SellDiff = New.Sell - Old.Sell;
            var actual = New.Calculation.ActualTotalCost;
            NewSellFloor = actual > 0 ? CostCalculator.SellFromCost(actual, SellFloorMarkup, MarginModes.Markup) : (double?)null;
            NewSellFloorGap = NewSellFloor.HasValue && New.Sell > 0 ? New.Sell - NewSellFloor.Value : (double?)null;
            SgaWarning = (Old.Calculation.GrandTotalUnitPrice > 0 || New.Calculation.GrandTotalUnitPrice > 0) && (Old.SgaWarning || New.SgaWarning);
            OldPrice = Old.Calculation.GrandTotalUnitPrice;
            NewPrice = New.Calculation.GrandTotalUnitPrice;
            PriceDelta = NewPrice - OldPrice;
            PricePercent = OldPrice != 0 ? PriceDelta / OldPrice * 100 : 0;
        }

        public CostSideMetrics Old { get; }
        public CostSideMetrics New { get; }

        /// <summary>仕入比（新÷旧、%）。</summary>
        public double? PurchaseRatio { get; }

        /// <summary>売値比（新÷旧、%）。</summary>
        public double? SellRatio { get; }

        public double PurchaseDiff { get; }
        public double SellDiff { get; }

        /// <summary>新単価で外掛け25%を維持できる最低売値。</summary>
        public double? NewSellFloor { get; }

        public double? NewSellFloorGap { get; }

        /// <summary>どちらかの利管費率が不自然な範囲。</summary>
        public bool SgaWarning { get; }

        /// <summary>旧の積み上げ単価（現行合意基準単価）。</summary>
        public double OldPrice { get; }

        /// <summary>新の積み上げ単価（今回提示単価）。</summary>
        public double NewPrice { get; }

        public double PriceDelta { get; }
        public double PricePercent { get; }
    }

    /// <summary>新旧の内訳対照表の1行。</summary>
    public sealed class CostDiffRow
    {
        public CostDiffRow(string kind, int? index, string name, string detail, double oldValue, double newValue, string percentText, string note)
        {
            Kind = kind;
            Index = index;
            Name = name;
            Detail = detail;
            OldValue = oldValue;
            NewValue = newValue;
            PercentText = percentText;
            Note = note;
        }

        /// <summary>material / process / process-total / other。</summary>
        public string Kind { get; }

        public int? Index { get; }
        public string Name { get; }
        public string Detail { get; }
        public double OldValue { get; }
        public double NewValue { get; }
        public double Diff => NewValue - OldValue;

        /// <summary>騰落率の表示（"12.34%"、"0%"、"新規追加"、"削除"など）。</summary>
        public string PercentText { get; }

        /// <summary>賃率・出来高の変化の説明。</summary>
        public string Note { get; }
    }

    /// <summary>新旧比較の操作（転記・スライド・逆算）と表。</summary>
    public static class CostComparison
    {
        /// <summary>
        /// 新旧の内訳対照表（EstiCompareの CompareResults の表）。
        /// 工程は番号で照合する。元の実装は旧にだけある工程を表示しなかったが、ここでは「削除」として行を出す。
        /// </summary>
        public static IReadOnlyList<CostDiffRow> DiffTable(CostEstimate oldEstimate, CostEstimate newEstimate)
        {
            var oc = CostCalculator.Calculate(oldEstimate);
            var nc = CostCalculator.Calculate(newEstimate);
            var rows = new List<CostDiffRow>();

            var mDiff = nc.NetMaterialCost - oc.NetMaterialCost;
            var mPct = oc.NetMaterialCost != 0 ? mDiff / oc.NetMaterialCost * 100 : 0;
            rows.Add(new CostDiffRow("material", null, "材料費/個", oldEstimate.Material.MaterialName + " → " + newEstimate.Material.MaterialName,
                oc.NetMaterialCost, nc.NetMaterialCost, mDiff != 0 ? Pct(mPct) : "0%", ""));

            for (var ni = 0; ni < newEstimate.Processes.Count; ni++)
            {
                var np = newEstimate.Processes[ni];
                var oi = oldEstimate.Processes.FindIndex(o => o.Index == np.Index);
                var op = oi >= 0 ? oldEstimate.Processes[oi] : null;
                if (!np.HasName && (op == null || !op.HasName)) continue;
                // 元の実装は processCosts[index−1] で引く。EstiCompareでは番号と並び順が常に一致するので、行の位置で引いても同じ値になる。
                var oldCost = oi >= 0 ? At(oc.ProcessCosts, oi) : 0;
                var newCost = At(nc.ProcessCosts, ni);
                var diff = newCost - oldCost;
                var pct = oldCost > 0 ? Pct(diff / oldCost * 100) : np.HasName ? "新規追加" : "通常";
                var note = new List<string>();
                var oldRate = op?.HourlyRate ?? 0;
                var oldYield = op?.YieldPerHour ?? 0;
                if (np.HourlyRate - oldRate != 0) note.Add("設定賃率: ¥" + Grouped(oldRate) + " → ¥" + Grouped(np.HourlyRate) + "/h");
                if (np.YieldPerHour - oldYield != 0) note.Add("出来高: " + Num(oldYield) + " → " + Num(np.YieldPerHour) + "個/h");
                var name = np.HasName ? np.ProcessName : op?.ProcessName ?? "";
                var detail = !string.IsNullOrWhiteSpace(np.WorkContent) ? np.WorkContent : op?.WorkContent ?? "";
                rows.Add(new CostDiffRow("process", np.Index, name, detail, oldCost, newCost, pct, string.Join(" ", note)));
            }
            // 旧にだけある工程（元の実装では表に出なかった）
            for (var oi = 0; oi < oldEstimate.Processes.Count; oi++)
            {
                var op = oldEstimate.Processes[oi];
                if (!op.HasName || newEstimate.Processes.Any(n => n.Index == op.Index)) continue;
                var oldCost = At(oc.ProcessCosts, oi);
                rows.Add(new CostDiffRow("process", op.Index, op.ProcessName, op.WorkContent, oldCost, 0, "削除", ""));
            }

            var tDiff = nc.TotalProcessCost - oc.TotalProcessCost;
            var tPct = oc.TotalProcessCost > 0 ? tDiff / oc.TotalProcessCost * 100 : 0;
            rows.Add(new CostDiffRow("process-total", null, "加工費 合計", "", oc.TotalProcessCost, nc.TotalProcessCost, Pct(tPct), ""));

            var xDiff = nc.TotalOtherExpenses - oc.TotalOtherExpenses;
            var xPct = oc.TotalOtherExpenses != 0 ? xDiff / oc.TotalOtherExpenses * 100 : 0;
            rows.Add(new CostDiffRow("other", null, "諸費（利管費・送料・調整）", "", oc.TotalOtherExpenses, nc.TotalOtherExpenses, xDiff != 0 ? Pct(xPct) : "0%", ""));
            return rows;
        }

        /// <summary>
        /// 旧単価の内訳をスライド率で新単価へ転記する（EstiCompareの「旧からスライド率一括転記」）。
        /// 材質名・投入量は新のまま。建値・kg単価・直接費・一式は小数2桁、賃率は100円単位、運賃は1円単位。
        /// </summary>
        public static CostResult<CostEstimate> SlideFromOld(CostEstimate oldEstimate, CostEstimate newEstimate, double ratePercent)
        {
            if (double.IsNaN(ratePercent)) return CostResult<CostEstimate>.Fail("スライド率を数値で入力してください (例: 5 → +5%)");
            if (ratePercent <= -100) return CostResult<CostEstimate>.Fail("スライド率が-100%以下です。賃率・単価が0または負になるため設定できません。");
            var m = 1 + ratePercent / 100;
            var result = newEstimate.Clone();
            result.BaseLotSize = oldEstimate.BaseLotSize;

            var mat = oldEstimate.Material.Clone();
            mat.MaterialName = newEstimate.Material.MaterialName;
            mat.InputWeightG = newEstimate.Material.InputWeightG;
            mat.BasePricePerKg = CostCalculator.Fixed2(oldEstimate.Material.BasePricePerKg * m);
            mat.ActualBasePricePerKg = oldEstimate.Material.ActualBasePricePerKg.HasValue
                ? CostCalculator.Fixed2(oldEstimate.Material.ActualBasePricePerKg.Value * m) : (double?)null;
            result.Material = mat;

            result.Processes = oldEstimate.Processes.Select(p =>
            {
                var c = p.Clone();
                c.HourlyRate = p.HourlyRate != 0 ? CostCalculator.Round100(p.HourlyRate * m) : 0;
                c.ActualHourlyRate = p.ActualHourlyRate.HasValue ? CostCalculator.Round100(p.ActualHourlyRate.Value * m) : (double?)null;
                c.DirectProcessingCost = p.DirectProcessingCost != 0 ? CostCalculator.Fixed2(p.DirectProcessingCost * m) : 0;
                c.KgPrice = p.KgPrice != 0 ? CostCalculator.Fixed2(p.KgPrice * m) : 0;
                c.LumpSumPrice = p.LumpSumPrice.HasValue ? CostCalculator.Fixed2(p.LumpSumPrice.Value * m) : (double?)null;
                return c;
            }).ToList();

            var log = oldEstimate.Logistics.Clone();
            log.FreightPerBox = CostCalculator.JsRound(oldEstimate.Logistics.FreightPerBox * m);
            log.ActualFreightPerBox = oldEstimate.Logistics.ActualFreightPerBox.HasValue
                ? CostCalculator.JsRound(oldEstimate.Logistics.ActualFreightPerBox.Value * m) : (double?)null;
            result.Logistics = log;
            return CostResult<CostEstimate>.Ok(result);
        }

        /// <summary>
        /// 全内訳を転記する。材料（材質名・投入量を除く）・工程・物流を source から写し、
        /// 品番・品名・完成品重量・利益率などの設定は dest のまま。
        /// </summary>
        public static CostEstimate CopyFullColumn(CostEstimate source, CostEstimate dest)
        {
            var result = dest.Clone();
            var mat = source.Material.Clone();
            mat.MaterialName = dest.Material.MaterialName;
            mat.InputWeightG = dest.Material.InputWeightG;
            result.Material = mat;
            result.Processes = source.Processes.Select(p => p.Clone()).ToList();
            result.Logistics = source.Logistics.Clone();
            return result;
        }

        /// <summary>工程だけを転記する。</summary>
        public static CostEstimate CopyProcesses(CostEstimate source, CostEstimate dest)
        {
            var result = dest.Clone();
            result.Processes = source.Processes.Select(p => p.Clone()).ToList();
            return result;
        }

        /// <summary>工程行を1つ追加する（上限なし）。</summary>
        public static CostEstimate AddProcess(CostEstimate est)
        {
            var result = est.Clone();
            result.Processes.Add(CostProcessRow.Blank(est.NextProcessIndex));
            return result;
        }

        /// <summary>
        /// 実態加工費/個から、客提示用の賃率・出来高・段取を逆算する（EstiCompareの「実態加工費から内訳を逆算」のAIを使わない部分）。
        /// 対象：工程名あり・ロックなし・加工費方式・実態加工費&gt;0。
        /// 反対側に同名で出来高&gt;0の工程があれば、その出来高・段取を使う（新旧で生産前提を揃える）。
        /// 無ければ今の出来高・段取のまま。賃率 = 実態加工費 ÷ (1/出来高 + 段取/ロット)、100円単位。
        /// </summary>
        public static CostInferResult InferBreakdownFromCost(CostEstimate est, CostEstimate opposite)
        {
            var lot = est.BaseLotSize > 0 ? est.BaseLotSize : 1;
            var targets = est.Processes.Where(p => p.HasName && !p.Locked && (p.ActualProcessingCostPerUnit ?? 0) > 0
                && CostCalculator.ResolveCalcMode(p) == CostCalcModes.Standard).Select(p => p.Index).ToList();
            if (targets.Count == 0)
                return new CostInferResult(null, 0, 0, "対象工程がありません。\n加工費方式の工程に「実態加工費(円/個)」を入力してから実行してください（ロック工程は除外）。");

            var anchors = new Dictionary<string, CostProcessRow>();
            foreach (var p in opposite.Processes)
                if (p.HasName && p.YieldPerHour > 0) anchors[p.ProcessName.Trim()] = p;

            var result = est.Clone();
            int anchored = 0, kept = 0;
            foreach (var proc in result.Processes)
            {
                if (proc.Locked || !targets.Contains(proc.Index)) continue;
                var cost = proc.ActualProcessingCostPerUnit ?? 0;
                double y, s;
                if (anchors.TryGetValue(proc.ProcessName.Trim(), out var a))
                {
                    anchored++;
                    y = a.YieldPerHour;
                    s = a.TotalHours;
                }
                else
                {
                    kept++;
                    y = proc.YieldPerHour;
                    s = proc.TotalHours;
                }
                var denom = (y > 0 ? 1 / y : 0) + (lot > 0 ? s / lot : 0);
                var rate = denom > 0 ? Math.Max(0, CostCalculator.Round100(cost / denom)) : 0;
                proc.YieldPerHour = y;
                proc.TotalHours = s;
                proc.HourlyRate = rate != 0 ? rate : proc.HourlyRate;
            }
            var parts = new List<string>();
            if (anchored > 0) parts.Add(anchored + "工程は反対側の出来高・段取を使って賃率を逆算しました。");
            if (kept > 0) parts.Add(kept + "工程は今の出来高・段取のまま賃率を逆算しました（反対側に同名の工程がありません）。");
            return new CostInferResult(result, anchored, kept, string.Join("\n", parts));
        }

        /// <summary>
        /// 目標売値（新単価）を変えたときの連動：仕入実費があれば、目標利益率（外掛け）を売値から求め直す。0以下・空は売値0。
        /// </summary>
        public static CostEstimate SetTargetUnitPrice(CostEstimate est, double sell)
        {
            var result = est.Clone();
            if (double.IsNaN(sell) || sell <= 0)
            {
                result.Adjustments.TargetUnitPrice = 0;
                return result;
            }
            var cost = PurchaseCost(est);
            result.Adjustments.TargetUnitPrice = sell;
            if (cost > 0) result.Adjustments.TargetProfitRate = CostCalculator.Fixed2(CostCalculator.RateFromCostSell(cost, sell, MarginModes.Markup));
            return result;
        }

        /// <summary>
        /// 目標利益率（外掛け）を変えたときの連動：仕入実費があれば目標売値を求め直す。100%以上は99.99%に補正（message を返す）。
        /// </summary>
        public static CostEstimate SetTargetProfitRate(CostEstimate est, double markup, out string? message)
        {
            message = null;
            if (!double.IsNaN(markup) && markup >= 100)
            {
                markup = 99.99;
                message = "目標利益率（外掛け）は100%未満で入力してください。99.99%に補正しました。";
            }
            var result = est.Clone();
            var cost = PurchaseCost(est);
            if (!double.IsNaN(markup) && cost > 0)
            {
                var sell = CostCalculator.SellFromCost(cost, markup, MarginModes.Markup);
                result.Adjustments.TargetProfitRate = markup;
                result.Adjustments.TargetUnitPrice = sell > 0 ? CostCalculator.Fixed2(sell) : 0;
            }
            else
            {
                result.Adjustments.TargetProfitRate = double.IsNaN(markup) ? 0 : markup;
            }
            return result;
        }

        /// <summary>客提示用利益率を外掛けで入力：内掛けに換算して保存する。負・空は0。</summary>
        public static CostEstimate SetClientMarkup(CostEstimate est, double markup)
        {
            var result = est.Clone();
            result.Adjustments.TargetProfitMarginOff = !double.IsNaN(markup) && markup >= 0 ? CostCalculator.ConvertRate(markup, MarginModes.Markup) : 0;
            return result;
        }

        /// <summary>客提示用利益率を内掛けで入力。</summary>
        public static CostEstimate SetClientMargin(CostEstimate est, double margin)
        {
            var result = est.Clone();
            result.Adjustments.TargetProfitMarginOff = double.IsNaN(margin) ? 0 : margin;
            return result;
        }

        /// <summary>利管費の外掛け・内掛けを切り替える。</summary>
        public static CostEstimate ToggleSgaMode(CostEstimate est)
        {
            var result = est.Clone();
            result.Adjustments.SgaCalcMode = est.Adjustments.Mode == MarginModes.Markup ? MarginModes.Margin : MarginModes.Markup;
            return result;
        }

        /// <summary>仕入実費（入力があればそれ、無ければ実原価）。</summary>
        public static double PurchaseCost(CostEstimate est) =>
            est.Adjustments.ActualPurchasePrice > 0 ? est.Adjustments.ActualPurchasePrice : CostCalculator.Calculate(est).ActualTotalCost;

        /// <summary>価格交渉用の確認メールの下書き（EstiCompareの定型文。AIは使わない）。</summary>
        public static string DraftNegotiationMail(CostEstimate oldEstimate, CostEstimate newEstimate)
        {
            var oldPrice = CostCalculator.Calculate(oldEstimate).GrandTotalUnitPrice;
            var newPrice = CostCalculator.Calculate(newEstimate).GrandTotalUnitPrice;
            var delta = newPrice - oldPrice;
            return "【価格交渉用アジェンダ確認メール（下書き）】\n\n"
                + "【お取引先サプライヤー企業名】 御中\n"
                + "調達・営業総括部 ご担当者様\n\n"
                + "平素より大変お世話になっております。\n"
                + "提示いただきました見積書（品番: " + newEstimate.PartNumber + "）の新旧査定内容を確認いたしました。\n\n"
                + "つきましては、今回の価格改定要求（現行合意 ¥" + F2(oldPrice) + " → 今回提示 ¥" + F2(newPrice) + "、改定差額 "
                + (delta >= 0 ? "+" : "") + "¥" + F2(delta) + "）について、VE利益確保に関係する下記項目的の査定要因につきまして、一度お打合せをさせていただきたく存じます。\n\n"
                + "【主な確認項目】\n"
                + "・素材料価格（旧 ¥" + Num(oldEstimate.Material.BasePricePerKg) + "/kg → 新 ¥" + Num(newEstimate.Material.BasePricePerKg) + "/kg）の上昇に伴う、スクラップ回収補填率の変動妥当性\n"
                + "・加工費工順における設備稼働賃率、および生産出来高（サイクルタイム）の諸元\n"
                + "・配送料、一般管理費の配賦基準\n\n"
                + "お忙しいところ恐縮ではございますが、改めて相互理解を深めるため、協議のお時間をいただけますと幸いです。\n"
                + "何卒よろしくお願い申し上げます。\n";
        }

        private static double At(IReadOnlyList<double> list, int i) => i >= 0 && i < list.Count ? list[i] : 0;

        internal static string Pct(double v) => v.ToString("F2", CultureInfo.InvariantCulture) + "%";

        private static string F2(double v) => v.ToString("F2", CultureInfo.InvariantCulture);

        private static string Num(double v) => v.ToString("0.############", CultureInfo.InvariantCulture);

        private static string Grouped(double v) => v.ToString("#,0.###", CultureInfo.InvariantCulture);
    }

    public sealed class CostInferResult
    {
        internal CostInferResult(CostEstimate? estimate, int anchored, int kept, string message)
        {
            Estimate = estimate;
            Anchored = anchored;
            Kept = kept;
            Message = message;
        }

        /// <summary>逆算後の見積。対象工程が無ければ null。</summary>
        public CostEstimate? Estimate { get; }

        /// <summary>反対側の出来高・段取を使った工程数。</summary>
        public int Anchored { get; }

        /// <summary>今の出来高・段取のまま逆算した工程数。</summary>
        public int Kept { get; }

        public string Message { get; }
    }
}
