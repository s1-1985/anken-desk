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
    /// 複数Lot見積（EstiCompareの MultiPatternSheet の移植。AIの相場照合は除く）。
    /// 1つの品番について、数量（Lot）ごとの単価を並べて作る。出来高・段取・材料は全Lot共通で、
    /// 賃率などの単価・目標単価・利管費はLotごとに持つ。段取費/個がロットで逓減するのが、数量で単価が変わる本体。
    /// 表は、行が工程と集計、列がLot（1つのLotに「単価・段取費/個・加工費/個」の3列）。
    /// </summary>
    internal sealed class CostMultiLotForm : Form, ILeaveConfirm, ICostScenarioView
    {
        private const int FixedColumns = 5;
        private const int SubColumns = 3;
        private static readonly Color LotRowColor = ColorTranslator.FromHtml("#EEF3FB");
        private static readonly Color FooterColor = ColorTranslator.FromHtml("#F6F4F0");
        private static readonly Color DisabledColor = ColorTranslator.FromHtml("#ECEAE6");
        private static readonly Color AmberBack = ColorTranslator.FromHtml("#FFF1CC");
        private static readonly Color SetupColor = ColorTranslator.FromHtml("#FFF8F0");

        private readonly AppServices _services;
        private readonly CostScenarioBar _bar;
        private readonly DataGridView _grid = new DataGridView();
        private readonly Label _summary = new Label();
        private readonly Font _bold = new Font("BIZ UDPGothic", 10F, FontStyle.Bold);
        private readonly Dictionary<string, TextBox> _baseBoxes = new Dictionary<string, TextBox>();
        private readonly Dictionary<string, double> _residuals = new Dictionary<string, double>();
        private CostEstimate _base;
        private List<CostLotPattern> _patterns;
        private bool _binding;
        private bool _refreshQueued;
        private bool _rebuildQueued;

        private enum RowKind
        {
            LotLabel,
            LotSize,
            LotUnit,
            Freight,
            Process,
            SetupTotal,
            Material,
            ProcessTotal,
            Prime,
            Shipping,
            SgaRate,
            Grand,
            Purchase,
            ActualMargin,
            Discount,
            Target,
            ReconcileRate,
            VsTarget,
            ReconcileResult,
        }

        private sealed class RowTag
        {
            public RowTag(RowKind kind, int processIndex = 0)
            {
                Kind = kind;
                ProcessIndex = processIndex;
            }

            public RowKind Kind { get; }

            public int ProcessIndex { get; }
        }

        private sealed class LotCalc
        {
            public LotCalc(CostLotPattern pattern, CostEstimate merged, CostCalculation calc)
            {
                Pattern = pattern;
                Merged = merged;
                Calc = calc;
            }

            public CostLotPattern Pattern { get; }

            public CostEstimate Merged { get; }

            public CostCalculation Calc { get; }
        }

        public CostMultiLotForm(AppServices services)
        {
            _services = services;
            UiStyle.Apply(this);
            Text = "複数Lot見積（数量別の単価）";
            ClientSize = new Size(1320, 860);
            MinimumSize = new Size(1000, 640);

            _base = CostMultiLot.NewBase(DateTime.Today);
            _patterns = CostMultiLot.SeedPatterns();

            _bar = new CostScenarioBar(services, CostScenarioKinds.MultiLot, "複数Lot見積（数量別の単価）", "複数Lot見積")
            {
                DataProvider = () => CostScenarioData.ForMultiLot(_base.Clone(), _patterns.Select(p => p.Clone())),
                DefaultNameProvider = DefaultName,
            };
            _bar.AddButton("新規", false, 90, NewSheet, "白紙の複数Lot見積を始めます（Lotは3件）。");
            _bar.AddButton("保存一覧から開く…", false, 190, OpenSheet, "保存した複数Lot見積を一覧から選んで開きます（削除も一覧から）。");
            _bar.AddButton("保存", true, 100, () => _bar.Save(false), "今の内容を保存します。開いている保存データがあれば上書きします。");
            _bar.AddButton("別名で保存", false, 130, () => _bar.Save(true), "今の内容を、新しい保存データとして保存します。");
            _bar.AddButton("品番取込…", false, 140, ImportBase,
                "保存してある新旧比較・複数品番の見積を、ベース（品番・材料・工程）に取り込みます。各Lotの単価も取込元の単価になります。");

            var gridPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 4, 12, 4) };
            BuildGrid();
            gridPanel.Controls.Add(_grid);

            var info = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 86,
                Padding = new Padding(12, 4, 12, 4),
                ForeColor = CostUi.Muted,
                Text = "段取費/個 ＝ 賃率 × 段取時間 ÷ ロット数。これがロットで逓減するのが、数量で単価が変わる本体です。出来高・段取時間は全Lot共通の生産前提。"
                    + "賃率は数量で調整できますが、100円単位が自然です（端数は黄色で示します）。仕入実費を入れると実態利益率を出し、下限利益率を下回ると ▲ で警告します。"
                    + "一発整合のあとに1円以上の残差が残るのは、賃率だけでは辻褄が合わないサインです。出来高・段取の前提を見直してください。",
            };

            Controls.Add(gridPanel);
            Controls.Add(info);
            Controls.Add(BuildToolbar());
            Controls.Add(_summary);
            Controls.Add(BuildBaseStrip());
            Controls.Add(_bar);

            _summary.Dock = DockStyle.Top;
            _summary.Height = 34;
            _summary.Padding = new Padding(12, 6, 12, 0);
            _summary.Font = new Font("BIZ UDPGothic", 11F, FontStyle.Bold);
            _summary.BackColor = Color.White;

            BindBase();
            Rebuild();
            _bar.SetDirty(false);
        }

        public bool ConfirmLeave() => _bar.ConfirmLeave();

        // ─── 組み立て ───────────────────────────────────────────────────────
        private Control BuildBaseStrip()
        {
            // 狭い画面では、入りきらない項目を次の行へ折り返す（右端で切れて見えなくならないように）
            var p = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                Padding = new Padding(12, 4, 12, 4),
                BackColor = Color.FromArgb(236, 238, 234),
            };
            void Field(string key, string label, int labelWidth, int width, bool number, string tip)
            {
                var cell = new Panel { Width = labelWidth + width + 14, Height = 40, Margin = new Padding(0) };
                var lab = new Label { Text = label, Left = 0, Top = 9, Width = labelWidth, Height = 24, Font = new Font("BIZ UDPGothic", 10.5F, FontStyle.Bold) };
                cell.Controls.Add(lab);
                var box = number ? CostUi.NumberBox(width) : new TextBox();
                box.SetBounds(labelWidth, 4, width, 30);
                box.Tag = key;
                box.TextChanged += (s, e) => OnBaseChanged(box);
                new ToolTip().SetToolTip(box, tip);
                new ToolTip().SetToolTip(lab, tip);
                cell.Controls.Add(box);
                p.Controls.Add(cell);
                _baseBoxes[key] = box;
            }

            Field("pn", "品番", 46, 150, false, "品番（全Lot共通）");
            Field("name", "品名", 46, 150, false, "品名（全Lot共通）");
            Field("mat", "材質", 46, 140, false, "材質・規格（全Lot共通）");
            Field("input", "投入量 g", 80, 80, true, "1個あたりの投入量（g）");
            Field("finished", "完成重量 g", 90, 80, true, "1個あたりの完成重量（g）。kg単価の工程の計算に使います。");
            var common = new Label { Text = "（全Lot共通の諸元）", Width = 160, Height = 24, Margin = new Padding(0, 9, 0, 7), ForeColor = CostUi.Muted };
            p.Controls.Add(common);
            p.SetFlowBreak(common, true);
            Field("price", "建値 円/kg", 92, 80, true, "材料の建値（客提示用、円/kg）");
            Field("actualPrice", "実際建値", 76, 80, true, "実際の建値（社内用、円/kg）。空欄なら建値と同じ。");
            Field("scrap", "スクラップ g", 98, 70, true, "1個あたりのスクラップ量（g）");
            Field("scrapPrice", "スクラップ建値", 116, 70, true, "スクラップの建値（円/kg）");
            Field("qty", "箱入り数", 76, 70, true, "1箱の入り数。Lotごとの「送料/箱」を1個あたりにするのに使います。");
            Field("min", "下限利益率 %", 110, 70, true, "実態利益率（内掛け）がこれを下回ると ▲ で警告します。");
            return p;
        }

        private Control BuildToolbar()
        {
            // 狭い画面では、入りきらないボタンを次の行へ折り返す
            var p = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                Padding = new Padding(12, 6, 12, 0),
            };
            void Add(string text, int width, Action action, string tip, bool primary = false)
            {
                var b = UiStyle.CreateButton(text, primary, width);
                b.Size = new Size(width, UiStyle.ButtonHeight);
                b.Margin = new Padding(0, 0, 6, 6);
                b.Click += (s, e) => action();
                new ToolTip().SetToolTip(b, tip);
                p.Controls.Add(b);
            }

            Add("Lotを追加", 110, AddLot, "白紙のLotを1件足します（最大" + CostMultiLot.MaxPatterns + "件）。");
            Add("選んだLotを複製", 160, DuplicateLot, "表で選んでいるLotを複製し、すぐ右に入れます。");
            Add("選んだLotを削除…", 170, DeleteLot, "表で選んでいるLotを消します（確認あり）。");
            Add("選んだLotを一発整合", 190, ReconcileSelected, "選んでいるLotを、そのLotの目標単価に合わせます（賃率を比例調整し、利管費率で合わせ、1円未満は固定調整で消し込み）。");
            Add("全Lot一発整合", 150, ReconcileAll, "目標単価のある全Lotを、それぞれの目標単価に合わせます。", true);
            Add("工程を追加", 110, AddProcess, "工程の入力行を1行足します。");
            Add("選んだ工程を削除…", 170, DeleteProcess, "表で選んでいる工程を消し、全Lotからその工程の単価を外します（確認あり）。");
            return p;
        }

        private void BuildGrid()
        {
            _grid.Dock = DockStyle.Fill;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.AllowUserToResizeRows = false;
            _grid.AllowUserToOrderColumns = false;
            _grid.RowHeadersVisible = false;
            _grid.SelectionMode = DataGridViewSelectionMode.CellSelect;
            _grid.MultiSelect = false;
            _grid.BackgroundColor = Color.White;
            _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            _grid.ColumnHeadersHeight = 48;
            _grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.True;
            _grid.RowTemplate.Height = 30;
            _grid.EditMode = DataGridViewEditMode.EditOnEnter;
            var font = new Font("BIZ UDPGothic", 10F);
            _grid.DefaultCellStyle.Font = font;
            _grid.ColumnHeadersDefaultCellStyle.Font = new Font("BIZ UDPGothic", 10F, FontStyle.Bold);
            _grid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewComboBoxCell) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            _grid.CellValueChanged += (s, e) => OnCellChanged(e.RowIndex, e.ColumnIndex);
            _grid.DataError += (s, e) => e.ThrowException = false;
        }

        // ─── 表の作り直し・値の更新 ─────────────────────────────────────────
        private List<CostProcessRow> InputRows()
        {
            var named = _base.Processes.Where(p => p.HasName).ToList();
            var blank = _base.Processes.FirstOrDefault(p => !p.HasName);
            if (blank != null) named.Add(blank);
            return named;
        }

        private static string RateLabel(string mode) =>
            mode == CostCalcModes.Kg ? "kg単価" : mode == CostCalcModes.Lump ? "一式/Lot" : mode == CostCalcModes.Direct ? "直接費" : "賃率（円/h）";

        /// <summary>行・列を作り直す（Lot・工程・方式が変わったとき）。選んでいたセルとスクロール位置は残す。</summary>
        private void Rebuild()
        {
            _rebuildQueued = false;
            var cur = _grid.CurrentCell;
            int curRow = cur?.RowIndex ?? -1, curCol = cur?.ColumnIndex ?? -1;
            var firstRow = _grid.RowCount > 0 ? _grid.FirstDisplayedScrollingRowIndex : 0;
            var firstCol = _grid.ColumnCount > FixedColumns ? _grid.FirstDisplayedScrollingColumnIndex : 0;

            _binding = true;
            try
            {
                _grid.SuspendLayout();
                _grid.Rows.Clear();
                _grid.Columns.Clear();

                DataGridViewTextBoxColumn Col(string header, int width, bool frozen)
                {
                    var c = new DataGridViewTextBoxColumn { HeaderText = header, Width = width, SortMode = DataGridViewColumnSortMode.NotSortable, Frozen = frozen };
                    _grid.Columns.Add(c);
                    return c;
                }

                Col("#", 34, true);
                Col("工程・項目", 196, true);
                Col("方式", 84, true);
                Col("出来高（個/h・共通）", 82, true);
                Col("段取（h・共通）", 70, true);

                var named = _base.Processes.Where(p => p.HasName).ToList();
                for (var i = 0; i < _patterns.Count; i++)
                {
                    var modes = named.Select(CostCalculator.ResolveCalcMode).Distinct().ToList();
                    var rateHeader = modes.Count == 1 ? RateLabel(modes[0]) : "賃率・単価";
                    var p = _patterns[i];
                    var c0 = Col((p.Label.Length > 0 ? p.Label : "Lot" + (i + 1)) + "\r\n" + rateHeader, 104, false);
                    var c1 = Col("段取費/個", 96, false);
                    var c2 = Col("加工費/個", 96, false);
                    c0.Tag = i;
                    c1.Tag = i;
                    c2.Tag = i;
                    c0.HeaderCell.Style.BackColor = CostUi.NewAccent;
                    c0.HeaderCell.Style.ForeColor = Color.White;
                }

                _grid.EnableHeadersVisualStyles = false;
                _grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(52, 46, 40);
                _grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;

                void AddRow(RowKind kind, string label, int processIndex = 0)
                {
                    var idx = _grid.Rows.Add();
                    var row = _grid.Rows[idx];
                    row.Tag = new RowTag(kind, processIndex);
                    row.Cells[1].Value = label;
                    if (kind == RowKind.Process)
                    {
                        // 方式は工程の行だけで選べる（列は文字の欄にして、工程の行だけ選択欄に差し替える）。
                        var mode = new DataGridViewComboBoxCell { FlatStyle = FlatStyle.Flat };
                        mode.Items.AddRange(CostCalcModes.All.Select(CostCalcModes.Label).Cast<object>().ToArray());
                        row.Cells[2] = mode;
                    }
                    else
                    {
                        for (var c = 0; c < FixedColumns; c++) row.Cells[c].ReadOnly = true;
                        row.Cells[1].Style.Font = _bold;
                        var back = kind <= RowKind.Freight ? LotRowColor : FooterColor;
                        foreach (DataGridViewCell cell in row.Cells) cell.Style.BackColor = back;
                    }
                }

                AddRow(RowKind.LotLabel, "Lot名");
                AddRow(RowKind.LotSize, "基準数（ロット数）");
                AddRow(RowKind.LotUnit, "単位");
                AddRow(RowKind.Freight, "送料/箱（空欄＝共通）");
                foreach (var proc in InputRows()) AddRow(RowKind.Process, proc.ProcessName, proc.Index);
                AddRow(RowKind.SetupTotal, "段取費合計/個");
                AddRow(RowKind.Material, "材料費/個");
                AddRow(RowKind.ProcessTotal, "加工費合計/個");
                AddRow(RowKind.Prime, "直製造原価/個");
                AddRow(RowKind.Shipping, "送料/個");
                AddRow(RowKind.SgaRate, "利管費率（%）・方式");
                AddRow(RowKind.Grand, "積み上げ単価");
                AddRow(RowKind.Purchase, "仕入実費/個（空欄＝実態）");
                AddRow(RowKind.ActualMargin, "実態利益率（内掛け）");
                AddRow(RowKind.Discount, "最小ロット比");
                AddRow(RowKind.Target, "目標単価（現行単価）");
                AddRow(RowKind.ReconcileRate, "帳尻利管費率");
                AddRow(RowKind.VsTarget, "積み上げ − 目標");
                AddRow(RowKind.ReconcileResult, "一発整合の結果");

                foreach (DataGridViewRow row in _grid.Rows)
                {
                    var tag = (RowTag)row.Tag;
                    if (tag.Kind == RowKind.SgaRate)
                    {
                        for (var i = 0; i < _patterns.Count; i++)
                        {
                            var combo = new DataGridViewComboBoxCell { FlatStyle = FlatStyle.Flat };
                            combo.Items.AddRange(MarginModes.Label(MarginModes.Markup), MarginModes.Label(MarginModes.Margin));
                            combo.Style.BackColor = FooterColor;
                            row.Cells[LotColumn(i, 1)] = combo;
                        }
                    }

                    if (tag.Kind == RowKind.ReconcileResult) row.Height = 48;
                    if (tag.Kind == RowKind.Grand || tag.Kind == RowKind.Target)
                    {
                        foreach (DataGridViewCell cell in row.Cells) cell.Style.Font = _bold;
                    }
                }

                Fill();
            }
            finally
            {
                _grid.ResumeLayout();
                _binding = false;
            }

            if (_grid.RowCount == 0 || !_grid.IsHandleCreated) return;
            _binding = true;
            try
            {
                if (curRow >= 0 && curRow < _grid.RowCount && curCol >= 0 && curCol < _grid.ColumnCount)
                {
                    _grid.CurrentCell = _grid.Rows[curRow].Cells[curCol];
                }

                _grid.FirstDisplayedScrollingRowIndex = Math.Max(0, Math.Min(firstRow, _grid.RowCount - 1));
                if (_grid.ColumnCount > FixedColumns)
                {
                    _grid.FirstDisplayedScrollingColumnIndex = Math.Min(Math.Max(firstCol, FixedColumns), _grid.ColumnCount - 1);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentOutOfRangeException)
            {
                // 選び直し・スクロールの復元ができないときは、そのままにする（値には影響しない）。
            }
            finally
            {
                _binding = false;
            }
        }

        private static int LotColumn(int lot, int sub) => FixedColumns + lot * SubColumns + sub;

        private List<LotCalc> Calcs() => _patterns.Select(p =>
        {
            var merged = CostCalculator.ApplyPattern(_base, p);
            return new LotCalc(p, merged, CostCalculator.Calculate(merged));
        }).ToList();

        /// <summary>今の行・列のまま、値と色だけを入れ直す。</summary>
        private void Fill()
        {
            var was = _binding;
            _binding = true;
            try
            {
                var calcs = Calcs();
                var reference = CostMultiLot.ReferencePattern(_patterns);
                var refPrice = reference == null ? 0 : calcs.First(c => c.Pattern == reference).Calc.GrandTotalUnitPrice;
                var min = _base.Adjustments.MinProfitRate ?? 0;
                var named = _base.Processes.Where(p => p.HasName).ToList();

                foreach (DataGridViewRow row in _grid.Rows)
                {
                    var tag = (RowTag)row.Tag;
                    if (tag.Kind == RowKind.Process) FillProcessFixed(row, tag.ProcessIndex);
                    for (var i = 0; i < calcs.Count; i++)
                    {
                        var c = calcs[i];
                        var p = c.Pattern;
                        var calc = c.Calc;
                        var v0 = row.Cells[LotColumn(i, 0)];
                        var v1 = row.Cells[LotColumn(i, 1)];
                        var v2 = row.Cells[LotColumn(i, 2)];
                        v0.ReadOnly = true;
                        v1.ReadOnly = !(v1 is DataGridViewComboBoxCell);
                        v2.ReadOnly = true;
                        v0.ToolTipText = "";
                        v1.ToolTipText = "";
                        v0.Style.ForeColor = UiStyle.Text;
                        v1.Style.ForeColor = UiStyle.Text;
                        v2.Style.ForeColor = UiStyle.Text;
                        v0.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
                        v1.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
                        v2.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
                        v1.Value = null;
                        v2.Value = null;
                        if (tag.Kind != RowKind.Process)
                        {
                            var back = tag.Kind <= RowKind.Freight ? LotRowColor : FooterColor;
                            v0.Style.BackColor = back;
                            v1.Style.BackColor = back;
                            v2.Style.BackColor = back;
                        }

                        switch (tag.Kind)
                        {
                            case RowKind.LotLabel:
                                v0.ReadOnly = false;
                                v0.Value = p.Label;
                                v0.Style.Alignment = DataGridViewContentAlignment.MiddleLeft;
                                v0.Style.BackColor = Color.White;
                                if (p == reference && _patterns.Count > 1) v1.Value = "← 基準";
                                v1.ToolTipText = p == reference && _patterns.Count > 1 ? "ロットが最小のLot。最小ロット比の基準です。" : "";
                                v1.Style.Alignment = DataGridViewContentAlignment.MiddleLeft;
                                break;
                            case RowKind.LotSize:
                                v0.ReadOnly = false;
                                v0.Value = CostUi.Input(p.BaseLotSize);
                                v0.Style.BackColor = Color.White;
                                break;
                            case RowKind.LotUnit:
                                v0.ReadOnly = false;
                                v0.Value = p.LotUnit;
                                v0.Style.Alignment = DataGridViewContentAlignment.MiddleLeft;
                                v0.Style.BackColor = Color.White;
                                break;
                            case RowKind.Freight:
                                v0.ReadOnly = false;
                                v0.Value = CostUi.Input(p.FreightPerBox);
                                v0.Style.BackColor = Color.White;
                                v1.Value = p.FreightPerBox.HasValue ? "" : "共通 " + CostUi.Yen0(_base.Logistics.FreightPerBox);
                                v1.Style.ForeColor = CostUi.Muted;
                                break;
                            case RowKind.Process:
                                FillProcessLot(c, tag.ProcessIndex, v0, v1, v2);
                                break;
                            case RowKind.SetupTotal:
                                v0.Value = CostUi.Yen(named.Sum(proc => SetupOf(c, proc.Index)));
                                v0.Style.ForeColor = CostUi.OldAccent;
                                break;
                            case RowKind.Material:
                                v0.Value = CostUi.Yen(calc.NetMaterialCost);
                                break;
                            case RowKind.ProcessTotal:
                                v0.Value = CostUi.Yen(calc.TotalProcessCost);
                                break;
                            case RowKind.Prime:
                                v0.Value = CostUi.Yen(calc.PrimeCost);
                                break;
                            case RowKind.Shipping:
                                v0.Value = CostUi.Yen(calc.ShippingCostPerUnit);
                                break;
                            case RowKind.SgaRate:
                                v0.ReadOnly = false;
                                v0.Value = CostUi.Input(p.SgaRatePercent);
                                v0.Style.BackColor = Color.White;
                                var sgaMode = MarginModes.Normalize(!string.IsNullOrEmpty(p.SgaCalcMode) ? p.SgaCalcMode : _base.Adjustments.SgaCalcMode);
                                v1.Value = MarginModes.Label(sgaMode);
                                v1.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
                                break;
                            case RowKind.Grand:
                                v0.Value = CostUi.Yen(calc.GrandTotalUnitPrice);
                                v0.Style.ForeColor = CostUi.NewAccent;
                                break;
                            case RowKind.Purchase:
                                v0.ReadOnly = false;
                                v0.Value = CostUi.Input(p.ActualPurchasePrice);
                                v0.Style.BackColor = Color.White;
                                v1.Value = p.ActualPurchasePrice > 0 ? "" : "実態 " + CostUi.Yen(calc.ActualTotalCost);
                                v1.Style.ForeColor = CostUi.Muted;
                                break;
                            case RowKind.ActualMargin:
                                var margin = CostMultiLot.ActualMargin(p, calc);
                                var low = margin.HasValue && min > 0 && margin.Value < min;
                                v0.Value = margin.HasValue ? (low ? "▲ " : "") + CostUi.Pct(margin) : "—";
                                v0.Style.ForeColor = low ? UiStyle.Danger : UiStyle.Text;
                                v0.ToolTipText = low ? "下限利益率 " + CostUi.Pct(min) + " を下回っています。" : "";
                                break;
                            case RowKind.Discount:
                                var isRef = p == reference;
                                var d = CostMultiLot.DiscountPercent(refPrice, calc.GrandTotalUnitPrice, isRef);
                                v0.Value = isRef ? "基準" : d.HasValue ? (d.Value > 0 ? "+" : d.Value < 0 ? "−" : "±") + Math.Abs(d.Value).ToString("0.0", CultureInfo.InvariantCulture) + "%" : "—";
                                v0.Style.ForeColor = d < 0 ? CostUi.Good : d > 0 ? UiStyle.Danger : UiStyle.Text;
                                break;
                            case RowKind.Target:
                                v0.ReadOnly = false;
                                v0.Value = CostUi.Input(p.TargetUnitPrice);
                                v0.Style.BackColor = Color.White;
                                break;
                            case RowKind.ReconcileRate:
                                var rate = CostMultiLot.ReconcileRate(_base, p, calc);
                                var bad = rate.HasValue && (rate.Value < CostReconcile.SgaMin || rate.Value > CostReconcile.SgaMax);
                                v0.Value = rate.HasValue ? (bad ? "▲ " : "") + CostUi.Pct(rate) : "—";
                                v0.Style.ForeColor = bad ? UiStyle.Danger : UiStyle.Text;
                                v0.ToolTipText = bad ? "利管費率が " + CostReconcile.SgaMin + "〜" + CostReconcile.SgaMax + "% の外です。賃率・出来高・段取の前提を見直してください。" : "";
                                break;
                            case RowKind.VsTarget:
                                if (p.TargetUnitPrice > 0)
                                {
                                    var diff = calc.GrandTotalUnitPrice - p.TargetUnitPrice;
                                    var ok = Math.Abs(diff) < 0.5;
                                    v0.Value = ok ? "✓ 整合" : CostUi.Signed(diff);
                                    v0.Style.ForeColor = ok ? CostUi.Good : CostUi.Warn;
                                }
                                else
                                {
                                    v0.Value = "—";
                                }

                                break;
                            case RowKind.ReconcileResult:
                                v0.Style.WrapMode = DataGridViewTriState.True;
                                v0.Style.Alignment = DataGridViewContentAlignment.MiddleLeft;
                                if (_residuals.TryGetValue(p.Id, out var w))
                                {
                                    if (double.IsNaN(w))
                                    {
                                        v0.Value = "▲ 目標単価を入れてください";
                                        v0.Style.ForeColor = UiStyle.Danger;
                                    }
                                    else if (Math.Abs(w) >= 1)
                                    {
                                        v0.Value = "▲ 残差 " + CostUi.Signed(w);
                                        v0.ToolTipText = "残差が1円以上残りました。賃率だけでは辻褄が合いません。出来高・段取の前提を見直してください。";
                                        v1.Value = "前提の見直しが必要";
                                        v1.Style.ForeColor = CostUi.Warn;
                                        v1.Style.WrapMode = DataGridViewTriState.True;
                                        v0.Style.ForeColor = CostUi.Warn;
                                    }
                                    else
                                    {
                                        v0.Value = "✓ 整合済み";
                                        v0.Style.ForeColor = CostUi.Good;
                                    }
                                }
                                else
                                {
                                    v0.Value = "";
                                }

                                break;
                        }
                    }
                }

                RefreshSummary(calcs);
            }
            finally
            {
                _binding = was;
            }
        }

        private void FillProcessFixed(DataGridViewRow row, int processIndex)
        {
            var proc = _base.Processes.First(p => p.Index == processIndex);
            var mode = CostCalculator.ResolveCalcMode(proc);
            var blank = !proc.HasName;
            row.Cells[0].Value = blank ? "＋" : proc.Index.ToString(CultureInfo.InvariantCulture);
            row.Cells[0].ReadOnly = true;
            row.Cells[1].Value = proc.ProcessName;
            row.Cells[1].ToolTipText = blank ? "工程名を入れると、工程が1つ増えます。" : "";
            row.Cells[1].Style.BackColor = blank ? ColorTranslator.FromHtml("#FCFCFA") : Color.White;
            row.Cells[2].Value = CostCalcModes.Label(mode);
            var std = mode == CostCalcModes.Standard;
            for (var c = 3; c <= 4; c++)
            {
                var cell = row.Cells[c];
                cell.ReadOnly = !std;
                cell.Style.BackColor = std ? ColorTranslator.FromHtml("#F0FAF4") : DisabledColor;
                cell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
                cell.Value = std ? CostUi.Input(c == 3 ? proc.YieldPerHour : proc.TotalHours) : "—";
            }
        }

        private static double SetupOf(LotCalc c, int processIndex)
        {
            var mp = c.Merged.Processes.FirstOrDefault(x => x.Index == processIndex);
            return mp == null ? 0 : CostCalculator.ProcessBreakdown(mp, c.Merged.BaseLotSize).Setup;
        }

        private void FillProcessLot(LotCalc c, int processIndex, DataGridViewCell v0, DataGridViewCell v1, DataGridViewCell v2)
        {
            var proc = _base.Processes.First(p => p.Index == processIndex);
            var mode = CostCalculator.ResolveCalcMode(proc);
            if (!proc.HasName)
            {
                v0.Value = "—";
                v1.Value = "—";
                v2.Value = "—";
                v0.Style.BackColor = DisabledColor;
                v1.Style.BackColor = DisabledColor;
                v2.Style.BackColor = DisabledColor;
                return;
            }

            v0.ReadOnly = false;
            var rate = CostMultiLot.RateOf(c.Pattern, processIndex, mode);
            if (rate.HasValue)
            {
                v0.Value = CostUi.Input(rate.Value) == "" ? "0" : CostUi.Input(rate.Value);
            }
            else
            {
                // Lotに単価が無ければ、ベースの単価で計算する（灰色で示す）。
                v0.Value = CostUi.Input(BaseRate(proc, mode));
                v0.Style.ForeColor = CostUi.Muted;
                v0.ToolTipText = "このLotの単価は未入力です。ベースの単価で計算しています。";
            }

            var odd = mode == CostCalcModes.Standard && rate.HasValue && rate.Value > 0 && Math.Abs(rate.Value % 100) > 1e-9;
            v0.Style.BackColor = odd ? AmberBack : Color.White;
            if (odd) v0.ToolTipText = "賃率は100円単位が自然です（端数があると、逆算で決めた値だと客先に疑われやすくなります）。";

            var showSetup = mode == CostCalcModes.Standard || mode == CostCalcModes.Lump;
            v1.Value = showSetup ? CostUi.Yen(SetupOf(c, processIndex)) : "—";
            v1.Style.BackColor = SetupColor;
            v1.Style.ForeColor = CostUi.OldAccent;
            var at = c.Merged.Processes.FindIndex(x => x.Index == processIndex);
            v2.Value = CostUi.Yen(at >= 0 && at < c.Calc.ProcessCosts.Count ? c.Calc.ProcessCosts[at] : 0);
            v2.Style.BackColor = Color.White;
            v2.Style.ForeColor = CostUi.NewAccent;
        }

        private static double BaseRate(CostProcessRow proc, string mode) =>
            mode == CostCalcModes.Kg ? proc.KgPrice : mode == CostCalcModes.Lump ? proc.LumpSumPrice ?? 0 : mode == CostCalcModes.Direct ? proc.DirectProcessingCost : proc.HourlyRate;

        private void RefreshSummary(List<LotCalc> calcs)
        {
            var pn = _base.PartNumber.Trim();
            var priced = calcs.Where(c => c.Calc.GrandTotalUnitPrice > 0).ToList();
            var range = priced.Count == 0 ? "単価 —"
                : "単価 " + CostUi.Yen(priced.Min(c => c.Calc.GrandTotalUnitPrice)) + " 〜 " + CostUi.Yen(priced.Max(c => c.Calc.GrandTotalUnitPrice));
            var unmatched = calcs.Count(c => c.Pattern.TargetUnitPrice > 0 && Math.Abs(c.Calc.GrandTotalUnitPrice - c.Pattern.TargetUnitPrice) >= 0.5);
            var noTarget = calcs.Count(c => c.Pattern.TargetUnitPrice <= 0);
            _summary.Text = (pn.Length > 0 ? pn : "（品番未設定）") + (string.IsNullOrWhiteSpace(_base.PartName) ? "" : " / " + _base.PartName!.Trim())
                + "　—　" + _patterns.Count + "Lot　" + range
                + (unmatched > 0 ? "　▲ 目標単価と合わないLot " + unmatched + "件" : "")
                + (noTarget > 0 ? "　－ 目標単価が未入力のLot " + noTarget + "件" : "");
            _summary.ForeColor = unmatched > 0 ? CostUi.Warn : UiStyle.Text;
        }

        /// <summary>入力のあと、表を作り直すか値を入れ直す（編集の確定が終わってから行う）。</summary>
        private void QueueRefresh(bool rebuild)
        {
            if (rebuild) _rebuildQueued = true;
            if (_refreshQueued) return;
            _refreshQueued = true;
            BeginInvoke((Action)(() =>
            {
                _refreshQueued = false;
                if (_rebuildQueued) Rebuild();
                else Fill();
            }));
        }

        // ─── 入力 ───────────────────────────────────────────────────────────
        private void OnCellChanged(int rowIndex, int columnIndex)
        {
            if (_binding || rowIndex < 0 || columnIndex < 0) return;
            var row = _grid.Rows[rowIndex];
            var tag = (RowTag)row.Tag;
            var cell = row.Cells[columnIndex];
            var text = Convert.ToString(cell.Value, CultureInfo.CurrentCulture) ?? "";

            bool Number(out double? value)
            {
                if (CostUi.TryParse(text, out value))
                {
                    cell.ErrorText = "";
                    return true;
                }

                cell.ErrorText = "数字で入力してください。";
                return false;
            }

            if (columnIndex < FixedColumns)
            {
                if (tag.Kind != RowKind.Process) return;
                var proc = _base.Processes.First(p => p.Index == tag.ProcessIndex);
                switch (columnIndex)
                {
                    case 1:
                        var wasNamed = proc.HasName;
                        proc.ProcessName = text.Trim();
                        _residuals.Clear();
                        Changed(wasNamed != proc.HasName);
                        return;
                    case 2:
                        var mode = CostCalcModes.All.FirstOrDefault(m => CostCalcModes.Label(m) == text) ?? CostCalcModes.Standard;
                        proc.CalcMode = mode;
                        if (mode != CostCalcModes.Direct) proc.IsDirectInput = false;
                        _residuals.Clear();
                        Changed(true);
                        return;
                    case 3:
                    case 4:
                        if (!Number(out var n)) return;
                        if (columnIndex == 3) proc.YieldPerHour = n ?? 0;
                        else proc.TotalHours = n ?? 0;
                        _residuals.Clear();
                        Changed(false);
                        return;
                }

                return;
            }

            var lot = (int)_grid.Columns[columnIndex].Tag;
            var sub = (columnIndex - FixedColumns) % SubColumns;
            var p = _patterns[lot];
            if (sub == 1)
            {
                if (tag.Kind != RowKind.SgaRate) return;
                p.SgaCalcMode = text == MarginModes.Label(MarginModes.Margin) ? MarginModes.Margin : MarginModes.Markup;
                _residuals.Remove(p.Id);
                Changed(false);
                return;
            }

            if (sub != 0) return;
            switch (tag.Kind)
            {
                case RowKind.LotLabel:
                    p.Label = text.Trim();
                    Changed(true);
                    return;
                case RowKind.LotUnit:
                    p.LotUnit = text.Trim();
                    Changed(false);
                    return;
            }

            if (!Number(out var v)) return;
            switch (tag.Kind)
            {
                case RowKind.LotSize:
                    p.BaseLotSize = v ?? 0;
                    break;
                case RowKind.Freight:
                    p.FreightPerBox = v;
                    break;
                case RowKind.Process:
                    var proc = _base.Processes.First(x => x.Index == tag.ProcessIndex);
                    var mode = CostCalculator.ResolveCalcMode(proc);
                    if (v.HasValue)
                    {
                        _patterns[lot] = p = CostMultiLot.SetRate(p, tag.ProcessIndex, mode, v.Value);
                    }
                    else
                    {
                        p.ProcessRates.Remove(tag.ProcessIndex);
                    }

                    break;
                case RowKind.SgaRate:
                    p.SgaRatePercent = v ?? 0;
                    break;
                case RowKind.Purchase:
                    p.ActualPurchasePrice = v;
                    break;
                case RowKind.Target:
                    p.TargetUnitPrice = v ?? 0;
                    break;
                default:
                    return;
            }

            _residuals.Remove(p.Id);
            Changed(false);
        }

        private void Changed(bool rebuild)
        {
            _bar.MarkDirty();
            QueueRefresh(rebuild);
        }

        private void OnBaseChanged(TextBox box)
        {
            if (_binding) return;
            var key = (string)box.Tag;
            var text = box.Text.Trim();
            double? v = null;
            var isText = key == "pn" || key == "name" || key == "mat";
            if (!isText)
            {
                if (!CostUi.TryParse(box.Text, out v))
                {
                    CostUi.MarkInvalid(box, true);
                    return;
                }

                CostUi.MarkInvalid(box, false);
            }

            var e = _base;
            switch (key)
            {
                case "pn": e.PartNumber = text; break;
                case "name": e.PartName = text; break;
                case "mat": e.Material.MaterialName = text; break;
                case "input": e.Material.InputWeightG = v ?? 0; break;
                case "finished": e.FinishedWeightG = v ?? 0; break;
                case "price": e.Material.BasePricePerKg = v ?? 0; break;
                case "actualPrice": e.Material.ActualBasePricePerKg = v; break;
                case "scrap": e.Material.ScrapWeightG = v ?? 0; break;
                case "scrapPrice": e.Material.ScrapPricePerKg = v ?? 0; break;
                case "qty": e.Logistics.QtyPerBox = v ?? 0; break;
                case "min": e.Adjustments.MinProfitRate = v; break;
            }

            _residuals.Clear();
            _bar.MarkDirty();
            QueueRefresh(false);
        }

        private void BindBase()
        {
            _binding = true;
            try
            {
                var e = _base;
                _baseBoxes["pn"].Text = e.PartNumber;
                _baseBoxes["name"].Text = e.PartName ?? "";
                _baseBoxes["mat"].Text = e.Material.MaterialName;
                _baseBoxes["input"].Text = CostUi.Input(e.Material.InputWeightG);
                _baseBoxes["finished"].Text = CostUi.Input(e.FinishedWeightG);
                _baseBoxes["price"].Text = CostUi.Input(e.Material.BasePricePerKg);
                _baseBoxes["actualPrice"].Text = CostUi.Input(e.Material.ActualBasePricePerKg);
                _baseBoxes["scrap"].Text = CostUi.Input(e.Material.ScrapWeightG);
                _baseBoxes["scrapPrice"].Text = CostUi.Input(e.Material.ScrapPricePerKg);
                _baseBoxes["qty"].Text = CostUi.Input(e.Logistics.QtyPerBox);
                _baseBoxes["min"].Text = CostUi.Input(e.Adjustments.MinProfitRate);
                foreach (var b in _baseBoxes.Values) CostUi.MarkInvalid(b, false);
            }
            finally
            {
                _binding = false;
            }
        }

        // ─── Lot・工程の操作 ────────────────────────────────────────────────
        private int? SelectedLot()
        {
            var cell = _grid.CurrentCell;
            if (cell != null && cell.ColumnIndex >= FixedColumns && _grid.Columns[cell.ColumnIndex].Tag is int lot && lot < _patterns.Count) return lot;
            MessageBox.Show(this, "表の中で、対象のLotの列（どの行でも可）を選んでから押してください。", "Lotを選ぶ", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return null;
        }

        private void EndGridEdit()
        {
            if (_grid.IsCurrentCellInEditMode) _grid.EndEdit();
        }

        private void AddLot()
        {
            EndGridEdit();
            try
            {
                _patterns = CostMultiLot.AddPattern(_patterns, string.IsNullOrEmpty(_base.LotUnit) ? "個" : _base.LotUnit);
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(this, ex.Message, "Lotを追加", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _bar.MarkDirty();
            Rebuild();
        }

        private void DuplicateLot()
        {
            EndGridEdit();
            var lot = SelectedLot();
            if (lot == null) return;
            try
            {
                _patterns = CostMultiLot.DuplicatePattern(_patterns, _patterns[lot.Value].Id);
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(this, ex.Message, "Lotを複製", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _bar.MarkDirty();
            Rebuild();
        }

        private void DeleteLot()
        {
            EndGridEdit();
            var lot = SelectedLot();
            if (lot == null) return;
            var p = _patterns[lot.Value];
            var ok = MessageBox.Show(this, "Lot「" + (p.Label.Length > 0 ? p.Label : "Lot" + (lot.Value + 1)) + "」を消します。このLotの数量・単価・目標単価も消えます。消しますか？",
                "Lotの削除", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (ok != DialogResult.Yes) return;
            _patterns.RemoveAt(lot.Value);
            _residuals.Remove(p.Id);
            _bar.MarkDirty();
            Rebuild();
        }

        private void ReconcileSelected()
        {
            EndGridEdit();
            var lot = SelectedLot();
            if (lot == null) return;
            Reconcile(new[] { lot.Value });
        }

        private void ReconcileAll()
        {
            EndGridEdit();
            if (_patterns.Count == 0) return;
            Reconcile(Enumerable.Range(0, _patterns.Count).ToList());
        }

        private void Reconcile(IReadOnlyList<int> lots)
        {
            foreach (var i in lots)
            {
                var p = _patterns[i];
                if (p.TargetUnitPrice <= 0)
                {
                    _residuals[p.Id] = double.NaN;
                    continue;
                }

                var (pattern, residual) = CostReconcile.ReconcilePattern(_base, p);
                _patterns[i] = pattern;
                _residuals[pattern.Id] = residual;
            }

            _bar.MarkDirty();
            Fill();
        }

        private void AddProcess()
        {
            EndGridEdit();
            if (_base.Processes.Any(p => !p.HasName))
            {
                MessageBox.Show(this, "表の「＋」の行に工程名を入れると、工程が増えます（入力行は1つずつ出ます）。", "工程を追加", MessageBoxButtons.OK, MessageBoxIcon.Information);
                FocusBlankRow();
                return;
            }

            _base = CostMultiLot.AddProcessRow(_base);
            Rebuild();
            FocusBlankRow();
        }

        private void FocusBlankRow()
        {
            foreach (DataGridViewRow row in _grid.Rows)
            {
                var tag = (RowTag)row.Tag;
                if (tag.Kind == RowKind.Process && !_base.Processes.First(p => p.Index == tag.ProcessIndex).HasName)
                {
                    _grid.CurrentCell = row.Cells[1];
                    return;
                }
            }
        }

        private void DeleteProcess()
        {
            EndGridEdit();
            var cell = _grid.CurrentCell;
            var tag = cell == null ? null : (RowTag)_grid.Rows[cell.RowIndex].Tag;
            var proc = tag != null && tag.Kind == RowKind.Process ? _base.Processes.First(p => p.Index == tag.ProcessIndex) : null;
            if (proc == null || !proc.HasName)
            {
                MessageBox.Show(this, "表の中で、消したい工程の行を選んでから押してください。", "工程を選ぶ", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var ok = MessageBox.Show(this, "工程「" + proc.ProcessName + "」を消します。出来高・段取と、全Lotのこの工程の単価も消えます。消しますか？",
                "工程の削除", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (ok != DialogResult.Yes) return;
            var (b, ps) = CostMultiLot.DeleteProcess(_base, _patterns, proc.Index);
            _base = b;
            _patterns = ps;
            _residuals.Clear();
            _bar.MarkDirty();
            Rebuild();
        }

        // ─── 新規・開く・取込 ───────────────────────────────────────────────
        private string DefaultName()
        {
            var pn = _base.PartNumber.Trim();
            return (pn.Length > 0 ? pn : "品番なし") + "　複数Lot　" + DateTime.Today.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        }

        private void LoadSheet(CostScenario? scenario, CostEstimate baseEstimate, List<CostLotPattern> patterns)
        {
            _base = CostJson.Normalize(baseEstimate.Clone());
            _patterns = patterns.Select(p => p.Clone()).ToList();
            _residuals.Clear();
            BindBase();
            Rebuild();
            _bar.Bind(scenario);
        }

        /// <summary>保存データを開く（案件画面から）。開けない中身なら偽。</summary>
        public bool OpenSaved(CostScenario scenario)
        {
            if (scenario.Kind != CostScenarioKinds.MultiLot || !scenario.CanOpen) return false;
            LoadSheet(scenario, scenario.Data.MultiPatternBase!, scenario.Data.QuantityPatterns ?? new List<CostLotPattern>());
            return true;
        }

        /// <summary>白紙の複数Lot見積に、ひも付け先と品番・品名を入れておく（案件画面・見積詳細から作るとき）。</summary>
        public void PresetNew(CostOrigin origin)
        {
            if (origin.PartNumber.Length > 0) _base.PartNumber = origin.PartNumber;
            if (origin.PartName.Length > 0) _base.PartName = origin.PartName;
            BindBase();
            Rebuild();
            _bar.PresetLink(origin.ProjectId, origin.AnkenId);
        }

        private void NewSheet()
        {
            EndGridEdit();
            if (!_bar.ConfirmLeave()) return;
            LoadSheet(null, CostMultiLot.NewBase(DateTime.Today), CostMultiLot.SeedPatterns());
        }

        private void OpenSheet()
        {
            EndGridEdit();
            if (!_bar.ConfirmLeave()) return;
            var s = _bar.PickScenario();
            if (s == null) return;
            if (s.Data.MultiPatternBase == null)
            {
                MessageBox.Show(this, "この保存データには複数Lot見積のベースが無いため、開けません。", "開けない", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            LoadSheet(s, s.Data.MultiPatternBase, s.Data.QuantityPatterns ?? new List<CostLotPattern>());
        }

        private void ImportBase()
        {
            EndGridEdit();
            var sources = CostImport.SourcesFor(CostScenarioKinds.MultiLot, _services.Db.ListCostScenarios());
            if (sources.Count == 0)
            {
                MessageBox.Show(this, "取り込める見積がありません。新旧比較か複数品番を保存すると、ここから取り込めます。", "品番取込", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (var dlg = new CostImportPickerForm(sources, "選んだ見積の品番・材料・工程を、この複数Lot見積のベースにします。各Lotの単価も取込元の単価で置き換わります（Lotの数量・目標単価・利管費は残ります）。"))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Selected == null) return;
                var ok = MessageBox.Show(this, "今のベース（品番・材料・工程）と、全Lotの工程の単価を、「" + dlg.Selected.Label + "」の内容で置き換えます。よろしいですか？",
                    "品番取込の確認", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                if (ok != DialogResult.Yes) return;
                var (b, ps) = CostMultiLot.ImportBase(dlg.Selected.Estimate, _patterns);
                _base = CostJson.Normalize(b);
                _patterns = ps;
                _residuals.Clear();
                BindBase();
                Rebuild();
                _bar.MarkDirty();
            }
        }
    }
}
