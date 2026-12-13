using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>
    /// 新旧比較の片側（旧単価または新単価）の入力と計算結果。EstiCompareの見開きの1列と、左の諸元のうちその列の分。
    /// 入力が変わるたびに見積（CostEstimate）を書き換え、Changed を出す。計算結果の表示は RefreshComputed で更新する。
    /// </summary>
    internal sealed class CostSidePanel : Panel
    {
        private const int LabelLeft = 10;
        private const int LabelWidth = 205;
        private const int BoxLeft = 220;
        private const int BoxWidth = 150;
        private const int UnitLeft = 376;
        private const int InfoLeft = 440;
        private const int ContentWidth = 680;
        private const int RowHeight = 36;

        private static readonly string[] Prefectures =
        {
            "北海道", "青森県", "岩手県", "宮城県", "秋田県", "山形県", "福島県", "茨城県", "栃木県", "群馬県", "埼玉県", "千葉県", "東京都", "神奈川県",
            "新潟県", "富山県", "石川県", "福井県", "山梨県", "長野県", "岐阜県", "静岡県", "愛知県", "三重県", "滋賀県", "京都府", "大阪府", "兵庫県",
            "奈良県", "和歌山県", "鳥取県", "島根県", "岡山県", "広島県", "山口県", "徳島県", "香川県", "愛媛県", "高知県", "福岡県", "佐賀県", "長崎県",
            "熊本県", "大分県", "宮崎県", "鹿児島県", "沖縄県",
        };

        private readonly bool _isNew;
        private readonly Func<CostEstimate> _other;
        private readonly Color _accent;
        private readonly List<Action> _binders = new List<Action>();
        private readonly List<Action> _computed = new List<Action>();
        private readonly DataGridView _grid = new DataGridView();
        private readonly Label _price = new Label();
        private readonly CostCompositionBar _bar = new CostCompositionBar();
        private readonly CostProfitGauge _gauge = new CostProfitGauge();
        private readonly TextBox _slideRate = CostUi.NumberBox(90);
        private TextBox? _sellBox;
        private TextBox? _rateBox;
        private TextBox? _clientMarginBox;
        private TextBox? _clientMarkupBox;
        private TextBox? _sgaBox;
        private Button? _sgaMode;
        private CostEstimate _est;
        private CostCalculation _calc;
        private bool _binding;
        private int _y;

        public CostSidePanel(bool isNew, CostEstimate estimate, Func<CostEstimate> other)
        {
            _isNew = isNew;
            _other = other;
            _est = estimate;
            _calc = CostCalculator.Calculate(estimate);
            _accent = isNew ? CostUi.NewAccent : CostUi.OldAccent;
            AutoScroll = true;
            BackColor = Color.White;
            BuildHeader();
            BuildProfit();
            BuildMaterial();
            BuildProcesses();
            BuildLogistics();
            BuildSga();
            BuildResult();
            Controls.Add(new Label { Left = 0, Top = _y, Width = 10, Height = 20 }); // 下の余白
            Bind();
        }

        /// <summary>入力が変わった（見積が書き換わった）。</summary>
        public event EventHandler? Changed;

        public CostEstimate Estimate
        {
            get => _est;
            set
            {
                _est = value;
                Bind();
            }
        }

        public bool IsNew => _isNew;

        private string SideName => _isNew ? "新単価" : "旧単価";

        private string OtherName => _isNew ? "旧単価" : "新単価";

        // ─── 組み立て ───────────────────────────────────────────────────────
        private void BuildHeader()
        {
            var head = new Panel { Left = 0, Top = 0, Width = ContentWidth, Height = 150, BackColor = _accent };
            head.Controls.Add(new Label
            {
                Text = _isNew ? "新単価" : "旧単価（現行）",
                Left = 12, Top = 8, Width = 300, Height = 30, ForeColor = Color.White,
                Font = new Font("BIZ UDPGothic", 15F, FontStyle.Bold),
            });
            head.Controls.Add(new Label
            {
                Text = _isNew ? "新しい仕入れ・新しい売値の設定" : "今の仕入れ・今の売値の確認",
                Left = 12, Top = 40, Width = 300, Height = 22, ForeColor = Color.White,
            });
            _price.SetBounds(320, 8, 308, 54);
            _price.ForeColor = Color.White;
            _price.TextAlign = ContentAlignment.MiddleRight;
            _price.Font = new Font("BIZ UDPGothic", 18F, FontStyle.Bold);
            head.Controls.Add(_price);

            var copy = UiStyle.CreateButton(_isNew ? "← 旧の原価内訳を転記" : "新の原価内訳を転記 →", false, 300);
            copy.SetBounds(12, 66, 300, UiStyle.ButtonHeight);
            copy.Click += (s, e) => CopyFullColumn();
            head.Controls.Add(copy);
            var tip = new ToolTip();
            tip.SetToolTip(copy, "材料の建値・スクラップ・工程・物流（原価内訳）だけを転記します。品番・材質・投入量・仕入実費・売値・利益率・利管費率は変えません。");

            if (_isNew)
            {
                head.Controls.Add(new Label { Text = "スライド率", Left = 12, Top = 116, Width = 90, Height = 24, ForeColor = Color.White });
                _slideRate.SetBounds(104, 112, 80, 28);
                head.Controls.Add(_slideRate);
                head.Controls.Add(new Label { Text = "%", Left = 188, Top = 116, Width = 24, Height = 24, ForeColor = Color.White });
                var slide = UiStyle.CreateButton("旧からスライド転記", false, 200);
                slide.SetBounds(216, 106, 200, UiStyle.ButtonHeight);
                slide.Click += (s, e) => SlideFromOld();
                head.Controls.Add(slide);
                tip.SetToolTip(slide, "旧単価の内訳に、スライド率を掛けて転記します（例：5 → +5%）。賃率は100円単位、建値・kg単価・一式は小数2桁、運賃は1円単位に丸めます。材質名・投入量は新単価のままです。");
            }

            Controls.Add(head);
            _y = head.Bottom + 6;
            _bar.SetBounds(LabelLeft, _y, ContentWidth - 20, 58);
            Controls.Add(_bar);
            _y += 64;
        }

        private void BuildProfit()
        {
            Section(_isNew ? "1. 売値・利益（社内のみ）" : "1. 現行の売値・利益（社内のみ）");
            Num("見積ロット", "", e => e.BaseLotSize, (e, v) => e.BaseLotSize = Math.Max(1, Math.Floor(v ?? 1)), false);
            var unit = new TextBox { Left = UnitLeft, Top = _y - RowHeight + 4, Width = 56 };
            unit.TextChanged += (s, e) =>
            {
                if (_binding) return;
                _est.LotUnit = unit.Text.Trim().Length > 0 ? unit.Text.Trim() : "個";
                RaiseChanged();
            };
            _binders.Add(() => unit.Text = _est.LotUnit);
            Controls.Add(unit);
            Controls.Add(new Label { Text = "/Lot（単位）", Left = InfoLeft, Top = _y - RowHeight + 8, Width = 180, Height = 24, ForeColor = CostUi.Muted });

            Num("仕入実費", "円/個", e => e.Adjustments.ActualPurchasePrice, (e, v) => e.Adjustments.ActualPurchasePrice = v ?? 0, false, "整合チェック用");

            if (_isNew)
            {
                _sellBox = Num("目標売値", "円/個", e => e.Adjustments.TargetUnitPrice, (e, v) =>
                {
                    var r = CostComparison.SetTargetUnitPrice(e, v ?? double.NaN);
                    e.Adjustments.TargetUnitPrice = r.Adjustments.TargetUnitPrice;
                    e.Adjustments.TargetProfitRate = r.Adjustments.TargetProfitRate;
                    Rebind(_rateBox);
                }, false);
                var locked = new CheckBox { Text = "ロック（固定）", Left = InfoLeft, Top = _y - RowHeight + 6, Width = 200, Height = 26 };
                new ToolTip().SetToolTip(locked, "ロックすると、自動補正で目標売値を変えません。");
                locked.CheckedChanged += (s, e) =>
                {
                    if (_binding) return;
                    _est.Adjustments.TargetPriceLocked = locked.Checked;
                    RaiseChanged();
                };
                _binders.Add(() => locked.Checked = _est.Adjustments.TargetPriceLocked);
                Controls.Add(locked);

                _rateBox = Num("目標利益率（外掛け）", "%", e => e.Adjustments.TargetProfitRate, (e, v) =>
                {
                    if (v.HasValue && v.Value >= 100) throw new FormatException("100%未満で入力してください。");
                    var r = CostComparison.SetTargetProfitRate(e, v ?? double.NaN, out _);
                    e.Adjustments.TargetProfitRate = r.Adjustments.TargetProfitRate;
                    e.Adjustments.TargetUnitPrice = r.Adjustments.TargetUnitPrice;
                    Rebind(_sellBox);
                }, false);
                _rateBox.Leave += (s, e) => CorrectProfitRate();
                Info(m => "内掛け " + CostUi.Pct(m.InternalMargin));
                Display("粗利益/個", m => CostUi.Yen(m.GrossPerUnit) + "　（仕入実費→目標売値 外掛け " + CostUi.Pct(m.Markup) + "）");
                Num("下限利益率", "%", e => e.Adjustments.MinProfitRate, (e, v) => e.Adjustments.MinProfitRate = v, true, "自動補正で下回らない");
            }
            else
            {
                _sellBox = Num("現行売価", "円/個", e => e.Adjustments.TargetUnitPrice, (e, v) => e.Adjustments.TargetUnitPrice = v ?? 0, false);
                Display("利益率", m => "外掛け " + CostUi.Pct(m.Markup) + "　内掛け " + CostUi.Pct(m.Margin));
                Display("粗利益/個", m => CostUi.Yen(m.GrossPerUnit));
            }

            Num("上限利益率（利管費の上限）", "%", e => e.Adjustments.MaxProfitRate, (e, v) => e.Adjustments.MaxProfitRate = v, true, "自動補正で上回らない");

            _clientMarginBox = Num("客提示用利益率（内掛け）", "%", e => e.Adjustments.TargetProfitMarginOff, (e, v) =>
            {
                e.Adjustments.TargetProfitMarginOff = CostComparison.SetClientMargin(e, v ?? double.NaN).Adjustments.TargetProfitMarginOff;
                Rebind(_clientMarkupBox);
            }, false);
            _clientMarkupBox = Num("客提示用利益率（外掛け）", "%", e => e.Adjustments.TargetProfitMarginOff > 0
                ? Math.Round(CostCalculator.ConvertRate(e.Adjustments.TargetProfitMarginOff, MarginModes.Margin), 4, MidpointRounding.AwayFromZero) : 0, (e, v) =>
            {
                e.Adjustments.TargetProfitMarginOff = CostComparison.SetClientMarkup(e, v ?? double.NaN).Adjustments.TargetProfitMarginOff;
                Rebind(_clientMarginBox);
            }, false);
            Display("提示原価（客先提出用）", m => m.Calculation.SuggestedPurchasePriceForClient > 0 && m.ClientMarginOff > 0
                ? CostUi.Yen0(m.Calculation.SuggestedPurchasePriceForClient) + (m.Calculation.MakeupGapAmount > 0.5
                    ? "　積み上げ不足（ゲタ） +" + CostUi.Yen0(m.Calculation.MakeupGapAmount)
                    : "　✓ 積み上げ充足")
                : "—（客提示用利益率が0のときは出しません）");
            TextField(_isNew ? "見積日" : "設定時期", e => e.Date, (e, v) => e.Date = v, _isNew ? "例：2026-12-01" : "例：202501");
        }

        private void BuildMaterial()
        {
            Section("2. 材料（材質・投入量は上の共通諸元）");
            Num("実際建値（仕入）", "円/kg", e => e.Material.ActualBasePricePerKg, (e, v) => e.Material.ActualBasePricePerKg = v, true, "空欄なら客先の建値");
            Num("建値（客先）", "円/kg", e => e.Material.BasePricePerKg, (e, v) => e.Material.BasePricePerKg = v ?? 0, false, "必須");
            Num("スクラップ量", "g", e => e.Material.ScrapWeightG, (e, v) => e.Material.ScrapWeightG = v ?? 0, false);
            Num("スクラップ建値", "円/kg", e => e.Material.ScrapPricePerKg, (e, v) => e.Material.ScrapPricePerKg = v ?? 0, false);
            TextField("材料の変動理由", e => e.Material.ChangeReason ?? "", (e, v) => e.Material.ChangeReason = v.Length > 0 ? v : null, "任意");
            Display("材料費/個", m => CostUi.Yen(m.Calculation.NetMaterialCost) + "　（実態 " + CostUi.Yen(m.Calculation.ActualNetMaterialCost) + "）");
        }

        private void BuildProcesses()
        {
            Section("3. 加工工程");
            var x = LabelLeft;
            Button Add(string text, int width, Action action, string tip)
            {
                var b = UiStyle.CreateButton(text, false, width);
                b.SetBounds(x, _y, width, UiStyle.ButtonHeight);
                b.Click += (s, e) => action();
                new ToolTip().SetToolTip(b, tip);
                Controls.Add(b);
                x += width + 6;
                return b;
            }

            Add(_isNew ? "旧から工程コピー" : "新から工程コピー", 160, CopyProcesses, OtherName + "の工程（賃率・出来高・段取など）を、この列へ上書きコピーします。");
            Add("工程を追加", 110, AddProcess, "工程の行を1つ足します（上限なし）。");
            Add("選んだ工程を削除", 160, RemoveProcess, "選んでいる工程の行を消します。工程名を空欄にしても、計算から外れます。");
            Add("実態加工費から逆算", 170, InferFromActual,
                "工程ごとの「実態加工費（円/個）」から、客提示用の賃率を逆算します（加工費方式・ロックなしの工程だけ）。" + OtherName + "に同名の工程があれば、その出来高・段取を使います。AIは使いません。");
            _y += UiStyle.ButtonHeight + 6;

            _grid.SetBounds(LabelLeft, _y, ContentWidth - 20, 260);
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.AllowUserToResizeRows = false;
            _grid.RowHeadersVisible = false;
            _grid.SelectionMode = DataGridViewSelectionMode.CellSelect;
            _grid.MultiSelect = false;
            _grid.BackgroundColor = Color.White;
            _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            _grid.ColumnHeadersHeight = 44;
            _grid.RowTemplate.Height = 30;
            _grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.True;
            _grid.EditMode = DataGridViewEditMode.EditOnEnter;
            AddColumn(new DataGridViewTextBoxColumn { Name = "No", HeaderText = "#", Width = 30, ReadOnly = true });
            AddColumn(new DataGridViewCheckBoxColumn { Name = "Lock", HeaderText = "ロック", Width = 46, ToolTipText = "ロック中の工程は、自動補正・逆算で変えません" });
            AddColumn(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = "工程名", Width = 100 });
            var mode = new DataGridViewComboBoxColumn { Name = "Mode", HeaderText = "方式", Width = 78, FlatStyle = FlatStyle.Flat };
            mode.Items.AddRange(CostCalcModes.All.Select(CostCalcModes.Label).Cast<object>().ToArray());
            AddColumn(mode);
            AddColumn(Number("Yield", "出来高（個/h）", 66));
            AddColumn(Number("Setup", "段取（h）", 56));
            AddColumn(Number("Value", "客提示の値", 80));
            AddColumn(new DataGridViewTextBoxColumn { Name = "Unit", HeaderText = "単位", Width = 50, ReadOnly = true });
            AddColumn(Number("Actual", "実態加工費（円/個）", 80));
            AddColumn(new DataGridViewTextBoxColumn { Name = "Cost", HeaderText = "加工費（円/個）", Width = 82, ReadOnly = true, DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleRight } });
            AddColumn(new DataGridViewTextBoxColumn { Name = "Work", HeaderText = "作業内容", Width = 120 });
            AddColumn(new DataGridViewTextBoxColumn { Name = "Note", HeaderText = "参考", Width = 240, ReadOnly = true });
            AddColumn(new DataGridViewTextBoxColumn { Name = "Reason", HeaderText = "変動理由（任意）", Width = 160 });
            var gridFont = new Font("BIZ UDPGothic", 10F);
            _grid.DefaultCellStyle.Font = gridFont;
            _grid.ColumnHeadersDefaultCellStyle.Font = gridFont;
            _grid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (_grid.IsCurrentCellDirty && (_grid.CurrentCell is DataGridViewCheckBoxCell || _grid.CurrentCell is DataGridViewComboBoxCell))
                {
                    _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                }
            };
            _grid.CellValueChanged += (s, e) => OnCellChanged(e.RowIndex, e.ColumnIndex);
            _grid.DataError += (s, e) => e.ThrowException = false;
            Controls.Add(_grid);
            _y = _grid.Bottom + 4;
            Display("加工費合計", m => CostUi.Yen(m.Calculation.TotalProcessCost) + "　（実態 " + CostUi.Yen(m.Calculation.ActualTotalProcessCost) + "）");
        }

        private void BuildLogistics()
        {
            Section("4. 物流");
            Num("箱入り数", "個/箱", e => e.Logistics.QtyPerBox, (e, v) => e.Logistics.QtyPerBox = v ?? 0, false, "必須");
            Num("運賃/箱", "円", e => e.Logistics.FreightPerBox, (e, v) => e.Logistics.FreightPerBox = v ?? 0, false, "必須");
            Num("実際運賃/箱", "円", e => e.Logistics.ActualFreightPerBox, (e, v) => e.Logistics.ActualFreightPerBox = v, true, "空欄なら運賃/箱");
            Num("送料/個 の直接入力", "円", e => e.Logistics.DirectShippingPerUnit, (e, v) => e.Logistics.DirectShippingPerUnit = v, true, "箱の計算より優先");
            Prefecture("発送元", e => e.Logistics.OriginPrefecture, (e, v) => e.Logistics.OriginPrefecture = v);
            Prefecture("送付先", e => e.Logistics.DestinationPrefecture, (e, v) => e.Logistics.DestinationPrefecture = v);
            Display("送料/個", m =>
            {
                var direct = (_est.Logistics.DirectShippingPerUnit ?? 0) > 0;
                var box = _est.FinishedWeightG > 0 && _est.Logistics.QtyPerBox > 0
                    ? "　箱重量 " + (_est.FinishedWeightG * _est.Logistics.QtyPerBox / 1000).ToString("0.00", CultureInfo.InvariantCulture) + "kg" : "";
                return CostUi.Yen(m.Calculation.ShippingCostPerUnit) + (direct ? "（直接入力）" : "（箱の計算）") + box;
            });
        }

        private void BuildSga()
        {
            Section("5. 利管費・調整");
            _sgaBox = Num("利管費率", "%", e => e.Adjustments.SgaRatePercent, (e, v) => e.Adjustments.SgaRatePercent = v ?? 0, false);
            _sgaMode = UiStyle.CreateButton("", false, 190);
            _sgaMode.SetBounds(InfoLeft, _y - RowHeight - 2, 190, UiStyle.ButtonHeight);
            _sgaMode.Click += (s, e) =>
            {
                _est.Adjustments.SgaCalcMode = CostComparison.ToggleSgaMode(_est).Adjustments.SgaCalcMode;
                Bind();
                RaiseChanged();
            };
            _binders.Add(() => _sgaMode.Text = "方式：" + MarginModes.Label(_est.Adjustments.Mode) + "（切替）");
            new ToolTip().SetToolTip(_sgaMode, "外掛け：利管費 = 材工費×率÷(1−率)。内掛け：利管費 = 材工費×率。切り替えても率の数字は変えません。");
            Controls.Add(_sgaMode);
            _y += 6;
            Num("利管費の固定調整", "円/個", e => e.Adjustments.SgaFixedAdjustment, (e, v) => e.Adjustments.SgaFixedAdjustment = v ?? 0, false, "自動補正が端数を入れる");
            Num("その他調整", "円/個", e => e.Adjustments.OtherAdjustment, (e, v) => e.Adjustments.OtherAdjustment = v ?? 0, false);
            Num("型費（別途）", "円", e => e.Adjustments.ToolingCost, (e, v) => e.Adjustments.ToolingCost = v ?? 0, false, "単価には含めない");
            Display("帳尻利管費率", m => "外掛け " + CostUi.Pct(m.ReconcileMarkup) + "　内掛け " + CostUi.Pct(m.ReconcileMargin) + "（材工費→売値）");
            Display("提示利管費率", m => CostUi.Pct(m.EmbeddedSgaRate) + "（見積書の積み上げに含まれる率）" + (m.SgaWarning ? "　▲ 利管費率が不自然（5%未満・30%超）" : ""));

            var x = LabelLeft;
            var fit = UiStyle.CreateButton(_isNew ? "目標売値に合わせる" : "現行売価に合わせる", false, 200);
            fit.SetBounds(x, _y, 200, UiStyle.ButtonHeight);
            fit.Click += (s, e) => FitToSell();
            new ToolTip().SetToolTip(fit, "売値から、利管費率だけを逆算します（賃率は変えません）。");
            Controls.Add(fit);
            var auto = UiStyle.CreateButton("自動補正（一発整合）", true, 220);
            auto.SetBounds(x + 206, _y, 220, UiStyle.ButtonHeight);
            auto.Click += (s, e) => AutoReconcile();
            new ToolTip().SetToolTip(auto, _isNew
                ? "目標売値に合うよう、賃率（ロックなしの加工費方式の工程）と利管費率を合わせます。ロックなしなら、下限利益率を下回らないよう売値を引き上げます。1円未満の端数は利管費の固定調整に入れます。"
                : "現行売価を固定して、賃率（ロックなしの加工費方式の工程）と利管費率を合わせます。1円未満の端数は利管費の固定調整に入れます。");
            Controls.Add(auto);
            _y += UiStyle.ButtonHeight + 8;
        }

        private void BuildResult()
        {
            Section("6. 計算結果");
            Display("材料費", m => CostUi.Yen(m.Calculation.NetMaterialCost));
            Display("加工費", m => CostUi.Yen(m.Calculation.TotalProcessCost));
            Display("材工費（直製造原価）", m => CostUi.Yen(m.Calculation.PrimeCost));
            Display("利管費", m => CostUi.Yen(m.Calculation.SgaCost) + "（" + MarginModes.Label(_est.Adjustments.Mode) + " " + CostUi.Pct(_est.Adjustments.SgaRatePercent) + "）");
            Display("送料・その他調整", m => CostUi.Yen(m.Calculation.ShippingCostPerUnit) + "　／　" + CostUi.Yen(_est.Adjustments.OtherAdjustment));
            Display("積み上げ単価", m => CostUi.Yen(m.Calculation.GrandTotalUnitPrice));
            Display(_isNew ? "目標売値との差" : "現行売価との差", m => m.GapToTarget.HasValue
                ? (Math.Abs(m.GapToTarget.Value) < 0.005 ? "±¥0.00　✓ 整合済み"
                    : CostUi.Signed(m.GapToTarget.Value) + (m.GapToTarget.Value < 0 ? "　▲ 積み上げが足りない" : "　▲ 積み上げが多い"))
                : "—（売値が未入力）");
            Display("提示原価の達成度", m => CostUi.Pct(m.FictionalProgress) + "（目標 " + CostUi.Yen(m.FictionalTarget) + "）");
            Display("実態原価", m => CostUi.Yen(m.Calculation.ActualTotalCost) + "（仕入実費＋実際の送料）");
            Display("実態の利益", m => CostUi.Yen(m.Calculation.ActualProfitAmount) + "（採用売値 " + CostUi.Yen(m.Calculation.AdjustedSellingPrice) + "）");
            Display("実態利益率", m => "外掛け " + CostUi.Pct(m.ActualMarkupRate) + "（仕入実費→積み上げ単価）");
            _gauge.SetBounds(LabelLeft, _y + 4, ContentWidth - 30, 52);
            Controls.Add(_gauge);
            _y = _gauge.Bottom + 10;
        }

        // ─── 部品 ───────────────────────────────────────────────────────────
        private void Section(string text)
        {
            _y += 6;
            Controls.Add(CostUi.SectionHeader(text, _accent, 0, _y, ContentWidth - 10));
            _y += 38;
        }

        private TextBox Num(string label, string unit, Func<CostEstimate, double?> get, Action<CostEstimate, double?> set, bool nullable, string? info = null)
        {
            AddLabel(label);
            var box = CostUi.NumberBox(BoxWidth);
            box.SetBounds(BoxLeft, _y + 2, BoxWidth, 28);
            var tip = new ToolTip();
            box.TextChanged += (s, e) =>
            {
                if (_binding) return;
                if (!CostUi.TryParse(box.Text, out var v))
                {
                    CostUi.MarkInvalid(box, true);
                    tip.SetToolTip(box, "数字で入力してください。");
                    return;
                }

                try
                {
                    set(_est, nullable ? v : v ?? 0);
                    CostUi.MarkInvalid(box, false);
                    tip.SetToolTip(box, "");
                    RaiseChanged();
                }
                catch (FormatException ex)
                {
                    CostUi.MarkInvalid(box, true);
                    tip.SetToolTip(box, ex.Message);
                }
            };
            box.Tag = (Action)(() =>
            {
                var v = get(_est);
                box.Text = nullable ? CostUi.Input(v) : CostUi.Input(v ?? 0);
                CostUi.MarkInvalid(box, false);
            });
            _binders.Add((Action)box.Tag);
            Controls.Add(box);
            if (unit.Length > 0) Controls.Add(new Label { Text = unit, Left = UnitLeft, Top = _y + 6, Width = 62, Height = 24, ForeColor = CostUi.Muted });
            if (info != null) Controls.Add(new Label { Text = info, Left = InfoLeft, Top = _y + 6, Width = ContentWidth - InfoLeft - 10, Height = 24, ForeColor = CostUi.Muted });
            _y += RowHeight;
            return box;
        }

        private void TextField(string label, Func<CostEstimate, string> get, Action<CostEstimate, string> set, string hint)
        {
            AddLabel(label);
            var box = new TextBox { Left = BoxLeft, Top = _y + 2, Width = 260 };
            box.TextChanged += (s, e) =>
            {
                if (_binding) return;
                set(_est, box.Text.Trim());
                RaiseChanged();
            };
            _binders.Add(() => box.Text = get(_est));
            Controls.Add(box);
            Controls.Add(new Label { Text = hint, Left = BoxLeft + 266, Top = _y + 6, Width = ContentWidth - BoxLeft - 276, Height = 24, ForeColor = CostUi.Muted });
            _y += RowHeight;
        }

        private void Prefecture(string label, Func<CostEstimate, string> get, Action<CostEstimate, string> set)
        {
            AddLabel(label);
            var box = new ComboBox { Left = BoxLeft, Top = _y + 2, Width = BoxWidth, DropDownStyle = ComboBoxStyle.DropDown };
            box.Items.AddRange(Prefectures.Cast<object>().ToArray());
            box.TextChanged += (s, e) =>
            {
                if (_binding) return;
                set(_est, box.Text.Trim());
                RaiseChanged();
            };
            _binders.Add(() => box.Text = get(_est) ?? "");
            Controls.Add(box);
            _y += RowHeight;
        }

        private void Display(string label, Func<CostSideMetrics, string> text)
        {
            AddLabel(label);
            var value = new Label { Left = BoxLeft, Top = _y + 6, Width = ContentWidth - BoxLeft - 10, Height = 24, Font = new Font("BIZ UDPGothic", 11F, FontStyle.Bold), ForeColor = _accent };
            Controls.Add(value);
            _computed.Add(() => value.Text = text(new CostSideMetrics(_est, _calc)));
            _y += RowHeight - 6;
        }

        // 直前の行の右側に、計算した補足を出す。
        private void Info(Func<CostSideMetrics, string> text)
        {
            var value = new Label { Left = InfoLeft, Top = _y - RowHeight + 6, Width = ContentWidth - InfoLeft - 10, Height = 24, ForeColor = CostUi.Muted };
            Controls.Add(value);
            _computed.Add(() => value.Text = text(new CostSideMetrics(_est, _calc)));
        }

        private void AddLabel(string text)
        {
            Controls.Add(new Label { Text = text, Left = LabelLeft, Top = _y + 6, Width = LabelWidth, Height = 24 });
        }

        private void AddColumn(DataGridViewColumn c)
        {
            c.SortMode = DataGridViewColumnSortMode.NotSortable;
            _grid.Columns.Add(c);
        }

        private static DataGridViewTextBoxColumn Number(string name, string header, int width) =>
            new DataGridViewTextBoxColumn { Name = name, HeaderText = header, Width = width, DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleRight } };

        // ─── 表示の更新 ─────────────────────────────────────────────────────
        private void Bind()
        {
            _binding = true;
            try
            {
                foreach (var b in _binders) b();
                BindGrid();
            }
            finally
            {
                _binding = false;
            }

            RefreshComputed();
        }

        private void Rebind(TextBox? box)
        {
            if (box == null || box.Focused) return;
            _binding = true;
            try
            {
                ((Action)box.Tag)();
            }
            finally
            {
                _binding = false;
            }
        }

        /// <summary>計算結果の表示を更新する（入力欄は書き換えない）。</summary>
        public void RefreshComputed()
        {
            _calc = CostCalculator.Calculate(_est);
            _price.Text = "見積単価 " + (_calc.GrandTotalUnitPrice > 0 ? CostUi.Yen0(_calc.GrandTotalUnitPrice) : "—");
            _bar.SetValues(_calc);
            var m = new CostSideMetrics(_est, _calc);
            _gauge.SetValues(m.ActualMarkupRate, _est.Adjustments.MinProfitRate ?? 0, _est.Adjustments.TargetProfitRate);
            foreach (var c in _computed) c();
            for (var i = 0; i < _grid.Rows.Count && i < _est.Processes.Count; i++) RefreshRowComputed(i);
        }

        private void BindGrid()
        {
            _grid.Rows.Clear();
            foreach (var p in _est.Processes)
            {
                var i = _grid.Rows.Add();
                BindRow(i, p);
            }
        }

        private void BindRow(int i, CostProcessRow p)
        {
            var row = _grid.Rows[i];
            var mode = CostCalculator.ResolveCalcMode(p);
            row.Cells["No"].Value = p.Index;
            row.Cells["Lock"].Value = p.Locked;
            row.Cells["Name"].Value = p.ProcessName;
            row.Cells["Work"].Value = p.WorkContent;
            row.Cells["Mode"].Value = CostCalcModes.Label(mode);
            var standard = mode == CostCalcModes.Standard;
            row.Cells["Yield"].Value = standard ? CostUi.Input(p.YieldPerHour) : "—";
            row.Cells["Setup"].Value = standard ? CostUi.Input(p.TotalHours) : "—";
            row.Cells["Yield"].ReadOnly = !standard;
            row.Cells["Setup"].ReadOnly = !standard;
            row.Cells["Yield"].Style.BackColor = standard ? Color.White : Color.Gainsboro;
            row.Cells["Setup"].Style.BackColor = standard ? Color.White : Color.Gainsboro;
            row.Cells["Value"].Value = CostUi.Input(ModeValue(p, mode));
            row.Cells["Unit"].Value = ModeUnit(mode);
            row.Cells["Actual"].Value = CostUi.Input(p.ActualProcessingCostPerUnit);
            row.Cells["Reason"].Value = p.ChangeReason ?? "";
            row.DefaultCellStyle.BackColor = p.Locked ? Color.FromArgb(232, 240, 250) : Color.White;
            foreach (DataGridViewCell c in row.Cells) c.ErrorText = "";
        }

        private void RefreshRowComputed(int i)
        {
            var p = _est.Processes[i];
            var row = _grid.Rows[i];
            var cost = i < _calc.ProcessCosts.Count ? _calc.ProcessCosts[i] : 0;
            var wasBinding = _binding;
            _binding = true;
            try
            {
                row.Cells["Cost"].Value = p.HasName ? CostUi.Yen(cost) : "";
                row.Cells["Note"].Value = Note(p, cost);
            }
            finally
            {
                _binding = wasBinding;
            }
        }

        // EstiCompareの工程行の小さな補足（タクト・段取の分・円/分、新単価なら旧との不一致と賃率の倍率、実態との比）。
        private string Note(CostProcessRow p, double cost)
        {
            if (!p.HasName) return "";
            var parts = new List<string>();
            var mode = CostCalculator.ResolveCalcMode(p);
            if (mode == CostCalcModes.Standard)
            {
                if (p.YieldPerHour > 0) parts.Add((3600 / p.YieldPerHour).ToString("0.0", CultureInfo.InvariantCulture) + "秒/個");
                if (p.TotalHours > 0) parts.Add("段取" + Math.Round(p.TotalHours * 60, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture) + "分");
                if (p.HourlyRate > 0) parts.Add((p.HourlyRate / 60).ToString("0.0", CultureInfo.InvariantCulture) + "円/分");
                if (_isNew)
                {
                    var op = _other().Processes.FirstOrDefault(o => o.Index == p.Index);
                    if (op != null && op.HasName)
                    {
                        if (Math.Abs(p.YieldPerHour - op.YieldPerHour) > 0.001) parts.Add("⚠ 出来高が旧（" + CostUi.Input(op.YieldPerHour) + "）と不一致");
                        if (Math.Abs(p.TotalHours - op.TotalHours) > 0.001) parts.Add("⚠ 段取が旧（" + CostUi.Input(op.TotalHours) + "）と不一致");
                        if (op.HourlyRate > 0 && p.HourlyRate > 0)
                        {
                            var ratio = p.HourlyRate / op.HourlyRate;
                            if (ratio > 1.5) parts.Add("賃率 旧の×" + ratio.ToString("0.0", CultureInfo.InvariantCulture) + (ratio > 3 ? " ⚠" : ""));
                        }
                    }
                }

                if ((p.ActualProcessingCostPerUnit ?? 0) > 0 && p.HourlyRate > 0)
                {
                    parts.Add("実態は客提示の" + (p.ActualProcessingCostPerUnit!.Value / Math.Max(0.0001, cost) * 100).ToString("0", CultureInfo.InvariantCulture) + "%");
                }
            }

            return string.Join("・", parts);
        }

        private static double ModeValue(CostProcessRow p, string mode)
        {
            switch (mode)
            {
                case CostCalcModes.Kg: return p.KgPrice;
                case CostCalcModes.Lump: return p.LumpSumPrice ?? 0;
                case CostCalcModes.Direct: return p.DirectProcessingCost;
                default: return p.HourlyRate;
            }
        }

        private static string ModeUnit(string mode)
        {
            switch (mode)
            {
                case CostCalcModes.Kg: return "円/kg";
                case CostCalcModes.Lump: return "円/lot";
                case CostCalcModes.Direct: return "円/個";
                default: return "円/h";
            }
        }

        private void OnCellChanged(int rowIndex, int colIndex)
        {
            if (_binding || rowIndex < 0 || colIndex < 0 || rowIndex >= _est.Processes.Count) return;
            var p = _est.Processes[rowIndex];
            var cell = _grid.Rows[rowIndex].Cells[colIndex];
            var name = _grid.Columns[colIndex].Name;
            var text = Convert.ToString(cell.Value, CultureInfo.InvariantCulture) ?? "";
            switch (name)
            {
                case "Lock":
                    p.Locked = cell.Value is bool b && b;
                    _grid.Rows[rowIndex].DefaultCellStyle.BackColor = p.Locked ? Color.FromArgb(232, 240, 250) : Color.White;
                    break;
                case "Name":
                    p.ProcessName = text;
                    break;
                case "Work":
                    p.WorkContent = text;
                    break;
                case "Reason":
                    p.ChangeReason = text.Trim().Length > 0 ? text : null;
                    break;
                case "Mode":
                    var mode = CostCalcModes.All.FirstOrDefault(m => CostCalcModes.Label(m) == text) ?? CostCalcModes.Standard;
                    p.CalcMode = mode;
                    if (mode != CostCalcModes.Direct) p.IsDirectInput = false;
                    _binding = true;
                    try
                    {
                        BindRow(rowIndex, p);
                    }
                    finally
                    {
                        _binding = false;
                    }

                    break;
                default:
                    if (!CostUi.TryParse(text, out var v))
                    {
                        cell.ErrorText = "数字で入力してください。";
                        return;
                    }

                    cell.ErrorText = "";
                    SetNumber(p, name, v);
                    break;
            }

            RaiseChanged();
        }

        private static void SetNumber(CostProcessRow p, string column, double? v)
        {
            switch (column)
            {
                case "Yield":
                    p.YieldPerHour = v ?? 0;
                    break;
                case "Setup":
                    p.TotalHours = v ?? 0;
                    break;
                case "Actual":
                    // 実態値は、空欄なら「客提示の値を使う」（EstiCompareと同じ）。
                    p.ActualProcessingCostPerUnit = v;
                    break;
                case "Value":
                    switch (CostCalculator.ResolveCalcMode(p))
                    {
                        case CostCalcModes.Kg:
                            p.KgPrice = v ?? 0;
                            break;
                        case CostCalcModes.Lump:
                            p.LumpSumPrice = v ?? 0;
                            break;
                        case CostCalcModes.Direct:
                            p.DirectProcessingCost = v ?? 0;
                            break;
                        default:
                            p.HourlyRate = v ?? 0;
                            break;
                    }

                    break;
            }
        }

        private void RaiseChanged()
        {
            RefreshComputed();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        // ─── 操作 ───────────────────────────────────────────────────────────
        private void Replace(CostEstimate est)
        {
            Estimate = est;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private void CopyFullColumn()
        {
            if (!Confirm(OtherName + "の原価内訳（材料の建値・スクラップ・工程・物流）を、" + SideName + "へ上書きします。\r\n品番・材質・投入量・仕入実費・売値・利益率・利管費率は変えません。続けますか？")) return;
            Replace(CostComparison.CopyFullColumn(_other(), _est));
        }

        private void CopyProcesses()
        {
            if (!Confirm(OtherName + "の工程を、" + SideName + "の工程へ上書きコピーします。続けますか？")) return;
            Replace(CostComparison.CopyProcesses(_other(), _est));
        }

        private void SlideFromOld()
        {
            if (!CostUi.TryParse(_slideRate.Text, out var rate) || !rate.HasValue)
            {
                Warn("スライド率を数値で入力してください（例：5 → +5%）。");
                return;
            }

            var r = CostComparison.SlideFromOld(_other(), _est, rate.Value);
            if (!r.Success)
            {
                Warn(r.Error!);
                return;
            }

            if (!Confirm("旧単価の内訳に " + rate.Value.ToString("+0.##;-0.##;0", CultureInfo.InvariantCulture) + "% を掛けて、新単価の材料・工程・物流・見積ロットへ上書きします。続けますか？")) return;
            Replace(r.Value);
        }

        private void AddProcess()
        {
            Replace(CostComparison.AddProcess(_est));
            if (_grid.Rows.Count > 0) _grid.CurrentCell = _grid.Rows[_grid.Rows.Count - 1].Cells["Name"];
        }

        private void RemoveProcess()
        {
            var cell = _grid.CurrentCell;
            if (cell == null || cell.RowIndex < 0 || cell.RowIndex >= _est.Processes.Count)
            {
                Warn("削除する工程の行を選んでください。");
                return;
            }

            var p = _est.Processes[cell.RowIndex];
            var label = "#" + p.Index + (p.HasName ? "「" + p.ProcessName + "」" : "（工程名なし）");
            if (!Confirm(SideName + "の工程 " + label + " を削除します。保存するまでは、画面を閉じれば元に戻せます。続けますか？")) return;
            var copy = _est.Clone();
            copy.Processes.RemoveAt(cell.RowIndex);
            Replace(copy);
        }

        private void InferFromActual()
        {
            var r = CostComparison.InferBreakdownFromCost(_est, _other());
            if (r.Estimate == null)
            {
                Warn(r.Message);
                return;
            }

            Replace(r.Estimate);
            MessageBox.Show(FindForm(), r.Message, "実態加工費から逆算", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void FitToSell()
        {
            var r = CostReconcile.ApplyFitToSellPrice(_est);
            if (!r.Success)
            {
                Warn(r.Error!);
                return;
            }

            Replace(r.Value);
        }

        private void AutoReconcile()
        {
            var r = CostReconcile.AutoReconcile(_est, _isNew);
            if (!r.Success)
            {
                Warn(r.Error!);
                return;
            }

            Replace(r.Estimate!);
            if (r.Messages.Count > 0)
            {
                MessageBox.Show(FindForm(), string.Join("\r\n\r\n", r.Messages), "自動補正（" + SideName + "）",
                    MessageBoxButtons.OK, r.Unresolved ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
            }
        }

        // 目標利益率に100%以上が入ったまま欄を離れたら、99.99%に直して知らせる（EstiCompareと同じ）。
        private void CorrectProfitRate()
        {
            if (_rateBox == null || !CostUi.TryParse(_rateBox.Text, out var v) || !v.HasValue || v.Value < 100) return;
            var r = CostComparison.SetTargetProfitRate(_est, v.Value, out var message);
            _est.Adjustments.TargetProfitRate = r.Adjustments.TargetProfitRate;
            _est.Adjustments.TargetUnitPrice = r.Adjustments.TargetUnitPrice;
            Bind();
            RaiseChanged();
            if (message != null) Warn(message);
        }

        private bool Confirm(string text) =>
            MessageBox.Show(FindForm(), text, "確認", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK;

        private void Warn(string text) =>
            MessageBox.Show(FindForm(), text, "確認してください", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
}
