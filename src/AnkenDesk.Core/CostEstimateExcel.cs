using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ClosedXML.Excel;

namespace AnkenDesk.Core
{
    /// <summary>
    /// 新旧の見積書をExcelに書き出す（EstiCompareの PrintSheet の「Excel出力」を移植）。
    /// シートは「新旧見積書」「旧単価明細」「新単価明細」「新旧比較サマリー」。金額は小数2桁に丸めて書く。
    /// </summary>
    public static class CostEstimateExcel
    {
        /// <summary>保存名（YYYYMMDD＋全角空白＋品番＋全角空白＋新旧見積比較.xlsx）。品番が無ければ「見積書」。</summary>
        public static string FileName(CostEstimate oldEstimate, CostEstimate newEstimate, DateTime today)
        {
            var pn = !string.IsNullOrWhiteSpace(newEstimate.PartNumber) ? newEstimate.PartNumber
                : !string.IsNullOrWhiteSpace(oldEstimate.PartNumber) ? oldEstimate.PartNumber : "見積書";
            return today.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + FolderNames.Separator
                + Sanitizer.FileName(pn.Trim()) + FolderNames.Separator + "新旧見積比較.xlsx";
        }

        public static void Save(string path, CostEstimate oldEstimate, CostEstimate newEstimate)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("保存先がありません。");
            var oldCalc = CostCalculator.Calculate(oldEstimate);
            var newCalc = CostCalculator.Calculate(newEstimate);
            using (var wb = new XLWorkbook())
            {
                var combined = Rows("旧単価", oldEstimate, oldCalc).ToList();
                combined.Add(new object?[] { "─────────────────────────────────────────────────────────────────────" });
                combined.AddRange(Rows("新単価", newEstimate, newCalc));
                Write(wb.Worksheets.Add("新旧見積書"), combined, new double[] { 20, 18, 20, 14, 14, 12, 10, 12, 12, 14, 12, 30 });
                Write(wb.Worksheets.Add("旧単価明細"), Rows("旧単価", oldEstimate, oldCalc), new double[] { 20, 16, 20, 14, 12, 30 });
                Write(wb.Worksheets.Add("新単価明細"), Rows("新単価", newEstimate, newCalc), new double[] { 20, 16, 20, 14, 12, 30 });
                Write(wb.Worksheets.Add("新旧比較サマリー"), Summary(oldCalc, newCalc), new double[] { 18, 14, 14, 14, 14 });
                wb.SaveAs(path);
            }
        }

        private static double R2(double v) => CostCalculator.Round2(v);

        private static IEnumerable<object?[]> Rows(string label, CostEstimate est, CostCalculation calc)
        {
            yield return new object?[] { "御見積書【" + label + "】" };
            yield return new object?[] { "品番", est.PartNumber, "品名", est.PartName ?? "", "見積基準数", est.BaseLotSize, est.LotUnit, "完成品重量(g)", est.FinishedWeightG };
            yield return new object?[] { "作成日", est.Date ?? "" };
            yield return new object?[0];
            yield return new object?[] { "■ 材料" };
            yield return new object?[] { "材質・寸法", "投入重量(g)", "建値(円/kg)", "実際建値(円/kg)", "スクラップ重量(g)", "スクラップ単価(円/kg)", "スクラップ控除(円)", "材料費/個(円)", "変動理由" };
            var m = est.Material;
            yield return new object?[]
            {
                m.MaterialName, m.InputWeightG, m.BasePricePerKg, (object?)m.ActualBasePricePerKg ?? "", m.ScrapWeightG, m.ScrapPricePerKg,
                R2(-calc.ScrapValue), R2(calc.NetMaterialCost), m.ChangeReason ?? "",
            };
            yield return new object?[0];
            yield return new object?[] { "■ 加工工程" };
            yield return new object?[] { "No", "工程名", "作業内容", "計算方式", "賃率(円/h)", "出来高(個/h)", "段取時間(h)", "kg単価(円/kg)", "一式金額(円)", "直接加工費(円)", "加工費/個(円)", "変動理由" };
            for (var i = 0; i < est.Processes.Count; i++)
            {
                var p = est.Processes[i];
                if (!p.HasName) continue;
                var mode = CostCalculator.ResolveCalcMode(p);
                var std = mode == CostCalcModes.Standard;
                yield return new object?[]
                {
                    p.Index, p.ProcessName, p.WorkContent ?? "", ModeLabel(mode),
                    std ? p.HourlyRate : (object)"", std ? p.YieldPerHour : (object)"", std ? p.TotalHours : (object)"",
                    mode == CostCalcModes.Kg ? p.KgPrice : (object)"",
                    mode == CostCalcModes.Lump ? (object?)p.LumpSumPrice ?? "" : "",
                    mode == CostCalcModes.Direct ? p.DirectProcessingCost : (object)"",
                    R2(i < calc.ProcessCosts.Count ? calc.ProcessCosts[i] : 0),
                    p.ChangeReason ?? "",
                };
            }
            yield return new object?[0];
            yield return new object?[] { "■ 費用内訳" };
            yield return new object?[] { "項目", "金額(円)" };
            yield return new object?[] { "直接材料費", R2(calc.NetMaterialCost) };
            yield return new object?[] { "加工費合計", R2(calc.TotalProcessCost) };
            yield return new object?[] { "直製造原価小計", R2(calc.PrimeCost) };
            yield return new object?[] { "利管費 (" + SgaShownRate(est, calc).ToString("F1", CultureInfo.InvariantCulture) + "%)", R2(calc.SgaCost) };
            yield return new object?[] { "送料/個", R2(calc.ShippingCostPerUnit) };
            if (est.Adjustments.OtherAdjustment != 0) yield return new object?[] { "その他調整", R2(est.Adjustments.OtherAdjustment) };
            yield return new object?[] { "御見積単価", R2(calc.GrandTotalUnitPrice) };
            if (est.Adjustments.ToolingCost > 0) yield return new object?[] { "型費（別途）", R2(est.Adjustments.ToolingCost) };
            yield return new object?[0];
            yield return new object?[] { "■ 社内参考" };
            yield return new object?[] { "実仕入原価", R2(calc.ActualTotalCost) };
            yield return new object?[] { "目標売価(外掛け)", R2(calc.RequiredSellingPrice) };
            yield return new object?[] { "下限売価(外掛け)", R2(calc.MinRequiredSellingPrice) };
            yield return new object?[] { "実利益率(外掛け%)", R2(calc.ActualProfitRate) };
            yield return new object?[] { "辻褄差異", R2(calc.AuditVariance) };
            yield return new object?[0];
        }

        /// <summary>見積書に出す利管費率（利管費 ÷ 直製造原価。客が金額から逆算した値と一致させる）。</summary>
        public static double SgaShownRate(CostEstimate est, CostCalculation calc) =>
            calc.PrimeCost > 0 ? calc.SgaCost / calc.PrimeCost * 100 : est.Adjustments.SgaRatePercent;

        public static string ModeLabel(string mode) =>
            mode == CostCalcModes.Kg ? "kg単価" : mode == CostCalcModes.Lump ? "一式" : mode == CostCalcModes.Direct ? "直接入力" : "標準";

        private static IEnumerable<object?[]> Summary(CostCalculation o, CostCalculation n)
        {
            object?[] Row(string label, double a, double b, bool pct = true) =>
                new object?[] { label, R2(a), R2(b), R2(b - a), pct ? (object)R2(a > 0 ? (b - a) / a * 100 : 0) : "" };
            yield return new object?[] { "新旧単価比較サマリー" };
            yield return new object?[0];
            yield return new object?[] { "項目", "旧単価", "新単価", "差額", "変化率(%)" };
            var diff = n.GrandTotalUnitPrice - o.GrandTotalUnitPrice;
            yield return new object?[] { "御見積単価", R2(o.GrandTotalUnitPrice), R2(n.GrandTotalUnitPrice), R2(diff), R2(o.GrandTotalUnitPrice > 0 ? diff / o.GrandTotalUnitPrice * 100 : 0) };
            yield return Row("材料費/個", o.NetMaterialCost, n.NetMaterialCost);
            yield return Row("加工費合計", o.TotalProcessCost, n.TotalProcessCost);
            yield return Row("直製造原価", o.PrimeCost, n.PrimeCost);
            yield return Row("利管費", o.SgaCost, n.SgaCost);
            yield return Row("送料/個", o.ShippingCostPerUnit, n.ShippingCostPerUnit);
            yield return Row("実原価合計", o.ActualTotalCost, n.ActualTotalCost);
            yield return Row("実利益率(外%)", o.ActualProfitRate, n.ActualProfitRate, pct: false);
        }

        private static void Write(IXLWorksheet ws, IEnumerable<object?[]> rows, double[] widths)
        {
            ws.Style.Font.FontName = "BIZ UDPGothic";
            var r = 1;
            foreach (var row in rows)
            {
                for (var c = 0; c < row.Length; c++)
                {
                    var cell = ws.Cell(r, c + 1);
                    switch (row[c])
                    {
                        case null: break;
                        case string s: cell.Value = s; break;
                        case int i: cell.Value = i; break;
                        case double d: cell.Value = d; break;
                        default: cell.Value = Convert.ToString(row[c], CultureInfo.InvariantCulture); break;
                    }
                }
                r++;
            }
            for (var i = 0; i < widths.Length; i++) ws.Column(i + 1).Width = widths[i];
        }
    }
}
