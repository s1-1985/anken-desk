using System;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>
    /// 原価見積（EstiCompareの移植）の画面で使う、数値の入力・表示と小さな描画部品。
    /// </summary>
    internal static class CostUi
    {
        public static readonly Color OldAccent = ColorTranslator.FromHtml("#B5451B");
        public static readonly Color NewAccent = ColorTranslator.FromHtml("#1E3A5F");
        public static readonly Color Muted = Color.FromArgb(90, 96, 100);
        public static readonly Color Good = ColorTranslator.FromHtml("#1A6B3A");
        public static readonly Color Warn = ColorTranslator.FromHtml("#9A6200");

        /// <summary>
        /// 数値の入力を読む。全角数字・カンマ・円記号・%・空白は許す。空欄は null（呼び出し側で0か「未入力」かを決める）。
        /// 読めない文字があれば false。
        /// </summary>
        public static bool TryParse(string? text, out double? value)
        {
            value = null;
            var sb = new StringBuilder();
            foreach (var ch in (text ?? "").Trim())
            {
                if (ch >= '０' && ch <= '９') sb.Append((char)('0' + (ch - '０')));
                else if (ch == '．') sb.Append('.');
                else if (ch == '－' || ch == 'ー' || ch == '−') sb.Append('-');
                else if (ch == '＋') sb.Append('+');
                else if (ch == ',' || ch == '，' || ch == '¥' || ch == '￥' || ch == '%' || ch == '％' || ch == ' ' || ch == '　' || ch == '円') continue;
                else sb.Append(ch);
            }

            var s = sb.ToString();
            if (s.Length == 0) return true;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && !double.IsNaN(v) && !double.IsInfinity(v))
            {
                value = v;
                return true;
            }

            return false;
        }

        /// <summary>入力欄に出す値。0は空欄（EstiCompareと同じ）。カンマは付けない（そのまま読み戻せるように）。</summary>
        public static string Input(double v) => v == 0 ? "" : v.ToString("0.############", CultureInfo.InvariantCulture);

        public static string Input(double? v) => v.HasValue ? v.Value.ToString("0.############", CultureInfo.InvariantCulture) : "";

        public static string Yen(double v) => "¥" + v.ToString("#,0.00", CultureInfo.InvariantCulture);

        public static string Yen0(double v) => "¥" + Math.Round(v, MidpointRounding.AwayFromZero).ToString("#,0", CultureInfo.InvariantCulture);

        public static string Yen(double? v) => v.HasValue ? Yen(v.Value) : "—";

        public static string Signed(double v) => (Math.Abs(v) < 0.005 ? "±" : v > 0 ? "+" : "−") + "¥" + Math.Abs(v).ToString("#,0.00", CultureInfo.InvariantCulture);

        public static string Pct(double? v) => v.HasValue ? v.Value.ToString("0.00", CultureInfo.InvariantCulture) + "%" : "—";

        public static string Num(double v) => v.ToString("#,0.##", CultureInfo.InvariantCulture);

        /// <summary>数値の入力欄。右寄せ。読めない値のときは背景を赤くし、ツールチップで知らせる。</summary>
        public static TextBox NumberBox(int width)
        {
            return new TextBox { Width = width, TextAlign = HorizontalAlignment.Right };
        }

        public static void MarkInvalid(TextBox box, bool invalid)
        {
            box.BackColor = invalid ? Color.FromArgb(253, 226, 222) : SystemColors.Window;
        }

        /// <summary>見出しの帯。</summary>
        public static Label SectionHeader(string text, Color accent, int left, int top, int width)
        {
            return new Label
            {
                Text = text,
                Left = left,
                Top = top,
                Width = width,
                Height = 30,
                Padding = new Padding(8, 6, 0, 0),
                ForeColor = accent,
                BackColor = Color.FromArgb(236, 238, 234),
                Font = new Font("BIZ UDPGothic", 10.5F, FontStyle.Bold),
            };
        }
    }

    /// <summary>
    /// 見積単価の構成（材料・加工・利管費・送料）の帯グラフ。色だけに頼らず、下に名前・金額・割合を文字で出す。
    /// </summary>
    internal sealed class CostCompositionBar : Control
    {
        private static readonly (string Name, Color Fill)[] Segments =
        {
            ("材料", ColorTranslator.FromHtml("#B5451B")),
            ("加工", ColorTranslator.FromHtml("#1E3A5F")),
            ("利管費", ColorTranslator.FromHtml("#6B3FA0")),
            ("送料", ColorTranslator.FromHtml("#1A6B3A")),
        };

        private double[] _values = new double[4];
        private double _total;

        public CostCompositionBar()
        {
            DoubleBuffered = true;
            Height = 58;
            Font = new Font("BIZ UDPGothic", 9.5F);
        }

        public void SetValues(CostCalculation calc)
        {
            _values = new[] { calc.NetMaterialCost, calc.TotalProcessCost, calc.SgaCost, calc.ShippingCostPerUnit };
            _total = calc.GrandTotalUnitPrice;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            var bar = new Rectangle(0, 2, Width - 1, 16);
            g.FillRectangle(Brushes.Gainsboro, bar);
            if (_total > 0)
            {
                var x = 0f;
                for (var i = 0; i < Segments.Length; i++)
                {
                    var w = (float)(Math.Max(0, _values[i]) / _total * bar.Width);
                    if (w <= 0) continue;
                    using (var b = new SolidBrush(Segments[i].Fill)) g.FillRectangle(b, x, bar.Top, Math.Min(w, bar.Width - x), bar.Height);
                    x += w;
                    if (x >= bar.Width) break;
                }
            }

            g.DrawRectangle(Pens.Gray, bar);
            for (var i = 0; i < Segments.Length; i++)
            {
                var pct = _total > 0 ? _values[i] / _total * 100 : 0;
                var text = Segments[i].Name + " " + CostUi.Yen(_values[i]) + "（" + pct.ToString("0.0", CultureInfo.InvariantCulture) + "%）";
                var col = i % 2;
                var row = i / 2;
                var px = col * (Width / 2);
                var py = 22 + row * 18;
                using (var b = new SolidBrush(Segments[i].Fill)) g.FillRectangle(b, px, py + 4, 10, 10);
                TextRenderer.DrawText(g, text, Font, new Point(px + 14, py), ForeColor);
            }
        }
    }

    /// <summary>
    /// 実態利益率のゲージ。下限利益率と目標利益率に対する位置を、帯と「目標達成／下限付近／下限割れ」の文字で示す。
    /// </summary>
    internal sealed class CostProfitGauge : Control
    {
        private double? _rate;
        private double _min;
        private double _target;

        public CostProfitGauge()
        {
            DoubleBuffered = true;
            Height = 52;
            Font = new Font("BIZ UDPGothic", 10F, FontStyle.Bold);
        }

        /// <summary>状態の文字（EstiCompareの ProfitGauge と同じ区分）。</summary>
        public static string Status(double? rate, double min, double target)
        {
            if (!rate.HasValue) return "—";
            if (target > 0 && rate.Value >= target) return "○ 目標達成";
            if (rate.Value >= min) return "△ 下限付近";
            return "▲ 下限割れ";
        }

        public void SetValues(double? rate, double min, double target)
        {
            _rate = rate;
            _min = min;
            _target = target;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            var status = Status(_rate, _min, _target);
            var color = status.StartsWith("○") ? CostUi.Good : status.StartsWith("△") ? CostUi.Warn : status.StartsWith("▲") ? UiStyle.Danger : CostUi.Muted;
            var head = "実態利益率 " + CostUi.Pct(_rate) + "　" + status + "　（下限 " + CostUi.Pct(_min) + "・目標 " + CostUi.Pct(_target) + "）";
            TextRenderer.DrawText(g, head, Font, new Point(0, 0), color);

            var bar = new Rectangle(0, 26, Width - 1, 14);
            g.FillRectangle(Brushes.Gainsboro, bar);
            var scale = Math.Max(40, Math.Max(_target, Math.Max(_min, _rate ?? 0)) * 1.25);
            if (_rate.HasValue && _rate.Value > 0)
            {
                var w = (float)(Math.Min(_rate.Value, scale) / scale * bar.Width);
                using (var b = new SolidBrush(color)) g.FillRectangle(b, bar.Left, bar.Top, w, bar.Height);
            }

            DrawMark(g, bar, _min / scale);
            if (_target > 0) DrawMark(g, bar, _target / scale);
            g.DrawRectangle(Pens.Gray, bar);
        }

        private static void DrawMark(Graphics g, Rectangle bar, double ratio)
        {
            if (ratio <= 0 || ratio > 1) return;
            var x = bar.Left + (float)(ratio * bar.Width);
            g.DrawLine(Pens.Black, x, bar.Top - 3, x, bar.Bottom + 3);
        }
    }
}
