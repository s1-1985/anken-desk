using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Printing;
using System.Globalization;
using System.Linq;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>
    /// 新旧の見積書を印刷する（EstiCompareの PrintSheet の「御見積書【旧単価】【新単価】」）。1ページに1列。
    /// 客先提示用の内訳だけを載せ、仕入実費・実際建値・実態加工費など社内用の値は載せない。
    /// </summary>
    internal sealed class CostEstimatePrinter
    {
        private readonly (string Label, CostEstimate Estimate)[] _pages;
        private int _page;

        public CostEstimatePrinter(CostEstimate oldEstimate, CostEstimate newEstimate)
        {
            _pages = new[] { ("旧単価", oldEstimate), ("新単価", newEstimate) };
        }

        public PrintDocument CreateDocument()
        {
            var doc = new PrintDocument { DocumentName = "新旧見積書" };
            doc.BeginPrint += (s, e) => _page = 0;
            doc.PrintPage += (s, e) =>
            {
                var (label, est) = _pages[_page];
                DrawPage(e.Graphics, e.MarginBounds, label, est);
                _page++;
                e.HasMorePages = _page < _pages.Length;
            };
            return doc;
        }

        /// <summary>見積書の行（印刷・テスト用）。社内用の値を含まない。</summary>
        public static IReadOnlyList<(string Left, string Right)> SummaryLines(CostEstimate est)
        {
            var calc = CostCalculator.Calculate(est);
            var lines = new List<(string, string)> { ("直接材料費", Money(calc.NetMaterialCost)) };
            for (var i = 0; i < est.Processes.Count && i < calc.ProcessCosts.Count; i++)
            {
                var p = est.Processes[i];
                if (p.HasName) lines.Add(("　" + p.ProcessName, Money(calc.ProcessCosts[i])));
            }

            lines.Add(("加工費合計", Money(calc.TotalProcessCost)));
            lines.Add(("直製造原価", Money(calc.PrimeCost)));
            lines.Add(("利管費（" + CostEstimateExcel.SgaShownRate(est, calc).ToString("0.0", CultureInfo.InvariantCulture) + "%）", Money(calc.SgaCost)));
            lines.Add(("送料/個", Money(calc.ShippingCostPerUnit)));
            if (est.Adjustments.OtherAdjustment != 0) lines.Add(("その他調整", Money(est.Adjustments.OtherAdjustment)));
            lines.Add(("御見積単価", Money(calc.GrandTotalUnitPrice)));
            if (est.Adjustments.ToolingCost > 0) lines.Add(("型費（別途）", Money(est.Adjustments.ToolingCost)));
            return lines;
        }

        private static void DrawPage(Graphics g, Rectangle area, string label, CostEstimate est)
        {
            var calc = CostCalculator.Calculate(est);
            using (var title = new Font("BIZ UDPGothic", 16F, FontStyle.Bold))
            using (var head = new Font("BIZ UDPGothic", 11F, FontStyle.Bold))
            using (var body = new Font("BIZ UDPGothic", 10F))
            using (var small = new Font("BIZ UDPGothic", 8.5F))
            {
                var y = (float)area.Top;
                g.DrawString("御 見 積 書 【" + label + "】", title, Brushes.Black, area.Left, y);
                var date = "作成日: " + (est.Date.Length > 0 ? est.Date : "—");
                var dw = g.MeasureString(date, body).Width;
                g.DrawString(date, body, Brushes.Black, area.Right - dw, y + 8);
                y += 40;
                g.DrawString("品番: " + Blank(est.PartNumber) + "　　品名: " + Blank(est.PartName) + "　　見積基準数: " + Int(est.BaseLotSize) + " " + est.LotUnit
                    + "　　完成品重量: " + Int(est.FinishedWeightG) + " g", body, Brushes.Black, area.Left, y);
                y += 30;

                y = Heading(g, "■ 材料", head, area, y);
                g.DrawString("材質・寸法: " + Blank(est.Material.MaterialName) + "　投入重量: " + Int(est.Material.InputWeightG) + " g　建値: " + Int(est.Material.BasePricePerKg) + " 円/kg",
                    body, Brushes.Black, area.Left, y);
                y += 22;
                if (calc.ScrapValue > 0)
                {
                    g.DrawString("スクラップ重量: " + Int(est.Material.ScrapWeightG) + " g　スクラップ単価: " + Int(est.Material.ScrapPricePerKg) + " 円/kg　スクラップ控除: ▲ ¥" + Money(calc.ScrapValue),
                        body, Brushes.Black, area.Left, y);
                    y += 22;
                }

                g.DrawString("材料費/個: ¥" + Money(calc.NetMaterialCost), head, Brushes.Black, area.Left, y);
                y += 32;

                y = Heading(g, "■ 加工工程", head, area, y);
                var cols = new[] { area.Left, area.Left + 50, area.Left + 220, area.Left + 430, area.Left + 560 };
                g.DrawString("No", head, Brushes.Black, cols[0], y);
                g.DrawString("工程名", head, Brushes.Black, cols[1], y);
                g.DrawString("作業内容", head, Brushes.Black, cols[2], y);
                g.DrawString("単価", head, Brushes.Black, cols[3], y);
                g.DrawString("加工費/個", head, Brushes.Black, cols[4], y);
                y += 24;
                var named = est.Processes.Select((p, i) => (p, i)).Where(t => t.p.HasName).ToList();
                if (named.Count == 0)
                {
                    g.DrawString("工程なし", body, Brushes.Gray, cols[1], y);
                    y += 22;
                }

                var shown = 0;
                foreach (var (p, i) in named)
                {
                    if (y > area.Bottom - 280)
                    {
                        g.DrawString("ほか " + (named.Count - shown) + " 工程（下の費用内訳を見てください）", small, Brushes.DimGray, cols[1], y);
                        y += 18;
                        break;
                    }

                    shown++;
                    g.DrawString(p.Index.ToString(CultureInfo.InvariantCulture), body, Brushes.Black, cols[0], y);
                    g.DrawString(p.ProcessName, body, Brushes.Black, new RectangleF(cols[1], y, 165, 22));
                    g.DrawString(p.WorkContent ?? "", body, Brushes.Black, new RectangleF(cols[2], y, 205, 22));
                    g.DrawString(Detail(p), body, Brushes.Black, cols[3], y);
                    g.DrawString("¥" + Money(i < calc.ProcessCosts.Count ? calc.ProcessCosts[i] : 0), body, Brushes.Black, cols[4], y);
                    y += 22;
                    if (!string.IsNullOrWhiteSpace(p.ChangeReason))
                    {
                        g.DrawString("└ 変動理由: " + p.ChangeReason, small, Brushes.DimGray, cols[1], y);
                        y += 18;
                    }
                }

                y += 12;
                y = Heading(g, "■ 費用内訳", head, area, y);
                foreach (var (left, right) in SummaryLines(est))
                {
                    var bold = left == "御見積単価";
                    var f = bold ? head : body;
                    g.DrawString(left, f, Brushes.Black, area.Left, y);
                    var text = "¥" + right;
                    var w = g.MeasureString(text, f).Width;
                    g.DrawString(text, f, Brushes.Black, area.Left + 420 - w, y);
                    y += bold ? 26 : 22;
                }
            }
        }

        private static float Heading(Graphics g, string text, Font font, Rectangle area, float y)
        {
            g.DrawString(text, font, Brushes.Black, area.Left, y);
            g.DrawLine(Pens.Black, area.Left, y + 22, area.Right, y + 22);
            return y + 28;
        }

        // EstiCompareの見積書の「単価」：標準工程は円/分、kgは円/kg、一式は金額、直接入力は円/個。
        private static string Detail(CostProcessRow p)
        {
            switch (CostCalculator.ResolveCalcMode(p))
            {
                case CostCalcModes.Kg: return Int(p.KgPrice) + "円/kg";
                case CostCalcModes.Lump: return "一式" + Int(p.LumpSumPrice ?? 0) + "円";
                case CostCalcModes.Direct: return Money(p.DirectProcessingCost) + "円/個";
                default: return (p.HourlyRate / 60).ToString("#,0.0", CultureInfo.InvariantCulture) + "円/分";
            }
        }

        private static string Money(double v) => v.ToString("#,0.00", CultureInfo.InvariantCulture);

        private static string Int(double v) => Math.Round(v, MidpointRounding.AwayFromZero).ToString("#,0", CultureInfo.InvariantCulture);

        private static string Blank(string? s) => string.IsNullOrWhiteSpace(s) ? "—" : s!;
    }
}
