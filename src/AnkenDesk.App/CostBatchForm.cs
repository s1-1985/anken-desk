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
    /// 複数品番同時比較（EstiCompareの BatchCompareSheet の移植）。
    /// 客先の一斉価格改定などで、複数の品番を横に並べて編集し、「揃える」で建値・利管費率・工程の単価を統一し、
    /// 品番ごとに目標単価へ一発整合する。表は、列が品番（最大10件）、行が項目。
    /// </summary>
    internal sealed class CostBatchForm : Form, ILeaveConfirm, ICostScenarioView
    {
        private const int LabelColumn = 0;
        private static readonly Color SectionColor = ColorTranslator.FromHtml("#E9EEF6");
        private static readonly Color ComputedColor = ColorTranslator.FromHtml("#F6F4F0");
        private static readonly Color DisabledColor = ColorTranslator.FromHtml("#ECEAE6");
        private static readonly Color AmberBack = ColorTranslator.FromHtml("#FFF1CC");
        private static readonly Color InternalColor = ColorTranslator.FromHtml("#FDECEC");

        private readonly AppServices _services;
        private readonly CostScenarioBar _bar;
        private readonly DataGridView _grid = new DataGridView();
        private readonly Label _summary = new Label();
        private readonly Label _modeNote = new Label();
        private readonly TextBox _supplierGroup = new TextBox();
        private readonly Button _detailToggle;
        private readonly Button _internalToggle;
        private readonly Font _bold = new Font("BIZ UDPGothic", 10F, FontStyle.Bold);
        private readonly Dictionary<string, double> _residuals = new Dictionary<string, double>();
        private List<CostBatchPart> _parts = new List<CostBatchPart>();
        private bool _showDetail = true;
        private bool _internalMode = true;
        private bool _binding;
        private bool _refreshQueued;
        private bool _rebuildQueued;

        private enum RowKind
        {
            Section,
            PartNumber,
            PartName,
            LotSize,
            LotUnit,
            MaterialName,
            MaterialPrice,
            InputWeight,
            FinishedWeight,
            ScrapWeight,
            ScrapPrice,
            MaterialCost,
            ProcCost,
            ProcMode,
            ProcValue,
            ProcYield,
            ProcSetup,
            ProcReason,
            ProcessTotal,
            SgaRate,
            SgaMode,
            Freight,
            QtyPerBox,
            Grand,
            ApparentSga,
            Purchase,
            OldPrice,
            Revision,
            Target,
            VsTarget,
            ReconcileResult,
            ActualMargin,
        }

        private sealed class RowTag
        {
            public RowTag(RowKind kind, string process = "")
            {
                Kind = kind;
                Process = process;
            }

            public RowKind Kind { get; }

            public string Process { get; }

            public bool IsDetail => Kind >= RowKind.ProcMode && Kind <= RowKind.ProcReason;
        }

        public CostBatchForm(AppServices services)
        {
            _services = services;
            UiStyle.Apply(this);
            Text = "複数品番同時比較（一斉改定）";
            ClientSize = new Size(1320, 860);
            MinimumSize = new Size(1000, 640);

            _bar = new CostScenarioBar(services, CostScenarioKinds.Batch, "複数品番同時比較（一斉改定）", "複数品番同時比較")
            {
                DataProvider = () => CostScenarioData.ForBatch(_parts.Select(p => p.Clone()), _supplierGroup.Text.Trim().Length > 0 ? _supplierGroup.Text.Trim() : null),
                DefaultNameProvider = DefaultName,
            };
            _bar.AddButton("新規", false, 90, NewSheet, "白紙の複数品番同時比較を始めます（品番なし）。");
            _bar.AddButton("保存一覧から開く…", false, 190, OpenSheet, "保存した複数品番同時比較を一覧から選んで開きます（削除も一覧から）。");
            _bar.AddButton("保存", true, 100, () => _bar.Save(false), "今の内容を保存します。開いている保存データがあれば上書きします。");
            _bar.AddButton("別名で保存", false, 130, () => _bar.Save(true), "今の内容を、新しい保存データとして保存します。");
            _bar.AddButton("取込…", false, 110, ImportPart,
                "保存してある新旧比較（新単価・旧単価）・複数Lotのベースを、品番として1件足します。新単価なら旧単価も引き継ぎます。");

            _detailToggle = UiStyle.CreateButton("工程の詳細を隠す", false, 170);
            _internalToggle = UiStyle.CreateButton("閲覧モードにする", false, 170);

            var gridPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 4, 12, 8) };
            BuildGrid();
            gridPanel.Controls.Add(_grid);

            _summary.Dock = DockStyle.Top;
            _summary.Height = 34;
            _summary.Padding = new Padding(12, 6, 12, 0);
            _summary.Font = new Font("BIZ UDPGothic", 11F, FontStyle.Bold);
            _summary.BackColor = Color.White;

            Controls.Add(gridPanel);
            Controls.Add(BuildAlignBar());
            Controls.Add(BuildToolbar());
            Controls.Add(_summary);
            Controls.Add(_bar);

            Rebuild();
            _bar.SetDirty(false);
        }

        public bool ConfirmLeave() => _bar.ConfirmLeave();

        // ─── 組み立て ───────────────────────────────────────────────────────
        private Control BuildToolbar()
        {
            // 7つ並べると1440px幅でも右端の「選んだ工程を全品番から削除…」が切れるので、入りきらない分は次の行へ折り返す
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

            Add("品番を追加", 110, AddBlankPart, "空の品番を1件足します（最大" + CostBatch.MaxParts + "件）。");
            Add("選んだ品番を削除…", 170, RemovePart, "表で選んでいる列の品番を消します（確認あり）。");
            Add("選んだ品番を一発整合", 190, ReconcileSelected, "選んでいる品番の賃率を目標単価へ自動調整します（100円単位に丸め、残差は利管費率と固定調整で消し込み）。");
            Add("全品番一発整合", 150, ReconcileAll, "目標単価のある全品番を、それぞれの目標単価に合わせます。", true);
            Add("工程を全品番に追加…", 190, AddProcessAll, "工程名を入れて、全品番に工程を足します。");
            Add("選んだ品番に工程を追加", 200, AddProcessToSelected, "選んでいる工程の行の工程を、選んでいる列の品番（その工程が無い品番）に足します。");
            Add("選んだ工程を全品番から削除…", 230, RemoveProcessAll, "選んでいる工程を、全品番から消します（確認あり）。");
            return p;
        }

        private Control BuildAlignBar()
        {
            var p = new Panel { Dock = DockStyle.Top, Height = UiStyle.ButtonHeight + 12 + 38 };
            var x = 12;
            void Add(Button b, int width, Action action, string tip)
            {
                b.SetBounds(x, 6, width, UiStyle.ButtonHeight);
                b.Click += (s, e) => action();
                new ToolTip().SetToolTip(b, tip);
                p.Controls.Add(b);
                x += width + 6;
            }

            Add(UiStyle.CreateButton("建値を揃える…", false, 150), 150, AlignMaterialPrice, "同じ材質の品番の材料建値を、その材質で最初（左）の品番の値に揃えます。材質の違う品番は変えません。");
            Add(UiStyle.CreateButton("利管費率を揃える…", false, 170), 170, AlignSga, "全品番の利管費率と方式（外掛け・内掛け）を、先頭（左端）の品番に揃えます。");
            Add(UiStyle.CreateButton("選んだ工程の単価を揃える…", false, 230), 230, AlignProcessRate, "選んでいる工程の方式・単価・出来高・段取を、その工程を持つ最初の品番に揃えます。");
            Add(_detailToggle, 170, ToggleDetail, "工程の方式・単価・出来高・段取・変更理由の行を、出すか隠すかを切り替えます。");
            Add(_internalToggle, 170, ToggleInternal, "社内モードでは実利益率を出します。客先と画面を共有するときは閲覧モードにしてください。");
            // 2段目：仕入先グループと表示モードの注意（1段目に並べると、1440px幅でも右端が切れるため）。
            var y2 = UiStyle.ButtonHeight + 14;
            p.Controls.Add(new Label { Text = "仕入先グループ（任意）", Left = 12, Top = y2 + 5, Width = 170, Height = 24 });
            _supplierGroup.SetBounds(186, y2, 220, 30);
            _supplierGroup.TextChanged += (s, e) => { if (!_binding) _bar.MarkDirty(); };
            p.Controls.Add(_supplierGroup);
            _modeNote.SetBounds(424, y2 + 4, 700, 26);
            _modeNote.Font = new Font("BIZ UDPGothic", 9.5F, FontStyle.Bold);
            p.Controls.Add(_modeNote);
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
            _grid.DefaultCellStyle.Font = new Font("BIZ UDPGothic", 10F);
            _grid.ColumnHeadersDefaultCellStyle.Font = _bold;
            _grid.EnableHeadersVisualStyles = false;
            _grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(52, 46, 40);
            _grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
            _grid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewComboBoxCell) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            _grid.CellValueChanged += (s, e) => OnCellChanged(e.RowIndex, e.ColumnIndex);
            _grid.DataError += (s, e) => e.ThrowException = false;
        }

        // ─── 表の作り直し・値の更新 ─────────────────────────────────────────
        private static string ValueLabel(string mode) =>
            mode == CostCalcModes.Kg ? "kg単価" : mode == CostCalcModes.Lump ? "一式" : mode == CostCalcModes.Direct ? "直接費" : "賃率";

        private void Rebuild()
        {
            _rebuildQueued = false;
            var cur = _grid.CurrentCell;
            int curRow = cur?.RowIndex ?? -1, curCol = cur?.ColumnIndex ?? -1;
            var firstRow = _grid.RowCount > 0 ? _grid.FirstDisplayedScrollingRowIndex : 0;
            var firstCol = _grid.ColumnCount > 1 ? _grid.FirstDisplayedScrollingColumnIndex : 0;
            var names = CostBatch.ProcessNames(_parts);

            _binding = true;
            try
            {
                _grid.SuspendLayout();
                _grid.Rows.Clear();
                _grid.Columns.Clear();
                _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "項目", Width = 250, Frozen = true, ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable });
                for (var i = 0; i < _parts.Count; i++)
                {
                    _grid.Columns.Add(new DataGridViewTextBoxColumn { Width = 172, SortMode = DataGridViewColumnSortMode.NotSortable, Tag = i });
                }

                void Row(RowKind kind, string label, string process = "")
                {
                    var idx = _grid.Rows.Add();
                    var row = _grid.Rows[idx];
                    row.Tag = new RowTag(kind, process);
                    row.Cells[LabelColumn].Value = label;
                    if (kind == RowKind.Section)
                    {
                        row.Height = 26;
                        foreach (DataGridViewCell c in row.Cells)
                        {
                            c.ReadOnly = true;
                            c.Style.BackColor = SectionColor;
                            c.Style.Font = _bold;
                            c.Style.ForeColor = CostUi.NewAccent;
                        }
                    }
                    else if (kind == RowKind.ProcCost)
                    {
                        row.Cells[LabelColumn].Style.Font = _bold;
                    }
                    else if (kind == RowKind.ProcMode || kind == RowKind.SgaMode)
                    {
                        for (var i = 0; i < _parts.Count; i++)
                        {
                            var has = kind == RowKind.SgaMode || FindProcess(_parts[i].Estimate, process) != null;
                            if (!has) continue;
                            var combo = new DataGridViewComboBoxCell { FlatStyle = FlatStyle.Flat };
                            if (kind == RowKind.SgaMode) combo.Items.AddRange(MarginModes.Label(MarginModes.Markup), MarginModes.Label(MarginModes.Margin));
                            else combo.Items.AddRange(CostCalcModes.All.Select(CostCalcModes.Label).Cast<object>().ToArray());
                            row.Cells[i + 1] = combo;
                        }
                    }
                }

                Row(RowKind.PartNumber, "品番");
                Row(RowKind.PartName, "品名");
                Row(RowKind.LotSize, "基準数（ロット）");
                Row(RowKind.LotUnit, "単位");
                Row(RowKind.Section, "▸ 材料");
                Row(RowKind.MaterialName, "材質");
                Row(RowKind.MaterialPrice, "材料建値 ¥/kg");
                Row(RowKind.InputWeight, "投入量 g");
                Row(RowKind.FinishedWeight, "完成品重量 g");
                Row(RowKind.ScrapWeight, "スクラップ g");
                Row(RowKind.ScrapPrice, "スクラップ建値 ¥/kg");
                Row(RowKind.MaterialCost, "材料費/個");
                Row(RowKind.Section, names.Count == 0 ? "▸ 工程別加工費（工程がありません。「工程を全品番に追加…」か取込で作ります）" : "▸ 工程別加工費");
                foreach (var n in names)
                {
                    Row(RowKind.ProcCost, n, n);
                    Row(RowKind.ProcMode, "　方式", n);
                    Row(RowKind.ProcValue, "　単価（賃率 円/h・kg単価・一式・直接費）", n);
                    Row(RowKind.ProcYield, "　出来高（個/h）", n);
                    Row(RowKind.ProcSetup, "　段取（h）", n);
                    Row(RowKind.ProcReason, "　変更理由（客先説明用）", n);
                }

                Row(RowKind.Section, "▸ 集計");
                Row(RowKind.ProcessTotal, "加工費合計/個");
                Row(RowKind.SgaRate, "利管費率 %");
                Row(RowKind.SgaMode, "利管費の方式");
                Row(RowKind.Freight, "送料/箱");
                Row(RowKind.QtyPerBox, "入数/箱");
                Row(RowKind.Grand, "積み上げ単価");
                Row(RowKind.ApparentSga, "架空利管費率（積上）");
                Row(RowKind.Purchase, "仕入実費/個（空欄＝実態原価）");
                Row(RowKind.OldPrice, "旧単価（参照）");
                Row(RowKind.Revision, "改定率");
                Row(RowKind.Target, "目標単価");
                Row(RowKind.VsTarget, "積み上げ − 目標");
                Row(RowKind.ReconcileResult, "一発整合の結果");
                Row(RowKind.ActualMargin, "実利益率（社内）");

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
                if (curRow >= 0 && curRow < _grid.RowCount && curCol >= 0 && curCol < _grid.ColumnCount && _grid.Rows[curRow].Visible)
                {
                    _grid.CurrentCell = _grid.Rows[curRow].Cells[curCol];
                }

                var visible = Enumerable.Range(0, _grid.RowCount).Where(i => _grid.Rows[i].Visible).ToList();
                var target = visible.Where(i => i >= firstRow).DefaultIfEmpty(visible.LastOrDefault()).First();
                _grid.FirstDisplayedScrollingRowIndex = target;
                if (_grid.ColumnCount > 1) _grid.FirstDisplayedScrollingColumnIndex = Math.Min(Math.Max(firstCol, 1), _grid.ColumnCount - 1);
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

        private static CostProcessRow? FindProcess(CostEstimate est, string name) => est.Processes.FirstOrDefault(p => p.ProcessName.Trim() == name);

        private static double ValueOf(CostProcessRow p, string mode) =>
            mode == CostCalcModes.Kg ? p.KgPrice : mode == CostCalcModes.Lump ? p.LumpSumPrice ?? 0 : mode == CostCalcModes.Direct ? p.DirectProcessingCost : p.HourlyRate;

        private static string RateKey(CostProcessRow p)
        {
            var m = CostCalculator.ResolveCalcMode(p);
            return m + ":" + CostCalculator.Round2(ValueOf(p, m)).ToString("R", CultureInfo.InvariantCulture);
        }

        private static string SgaKey(CostEstimate e) => e.Adjustments.Mode + ":" + CostCalculator.Round2(e.Adjustments.SgaRatePercent).ToString("R", CultureInfo.InvariantCulture);

        /// <summary>今の行・列のまま、値・色・表示を入れ直す。</summary>
        private void Fill()
        {
            var was = _binding;
            _binding = true;
            try
            {
                var calcs = _parts.Select(p => CostCalculator.Calculate(p.Estimate)).ToList();
                var sgaDiffers = CostBatch.SgaDiffers(_parts);
                var anyMatDiff = _parts.Any(p => CostBatch.MaterialPriceDiffers(_parts, p));

                for (var i = 0; i < _parts.Count; i++)
                {
                    var e = _parts[i].Estimate;
                    var col = _grid.Columns[i + 1];
                    col.HeaderText = (i == 0 ? "【基準】" : "") + (e.PartNumber.Trim().Length > 0 ? e.PartNumber.Trim() : "品番" + (i + 1))
                        + "\r\n" + (string.IsNullOrWhiteSpace(e.PartName) ? "" : e.PartName!.Trim());
                    col.HeaderCell.Style.BackColor = i == 0 ? CostUi.OldAccent : Color.FromArgb(52, 46, 40);
                }

                foreach (DataGridViewRow row in _grid.Rows)
                {
                    var tag = (RowTag)row.Tag;
                    row.Visible = (!tag.IsDetail || _showDetail) && (tag.Kind != RowKind.ActualMargin || _internalMode);
                    if (tag.Kind == RowKind.Section) continue;

                    var label = row.Cells[LabelColumn];
                    label.Style.BackColor = tag.Kind == RowKind.ActualMargin ? InternalColor : Color.White;
                    if (tag.Kind == RowKind.MaterialPrice) label.Value = "材料建値 ¥/kg" + (anyMatDiff ? "　▲ 同じ材質で不一致" : "");
                    if (tag.Kind == RowKind.SgaRate) label.Value = "利管費率 %" + (sgaDiffers ? "　▲ 不一致" : "");
                    if (tag.Kind == RowKind.ProcCost) label.Value = tag.Process + (CostBatch.ProcessRateDiffers(_parts, tag.Process) ? "　▲ 単価不一致" : "");
                    if (tag.Kind == RowKind.MaterialPrice || tag.Kind == RowKind.SgaRate || tag.Kind == RowKind.ProcCost)
                    {
                        label.Style.ForeColor = ((string)label.Value).Contains("▲") ? CostUi.Warn : UiStyle.Text;
                    }

                    for (var i = 0; i < _parts.Count; i++)
                    {
                        FillCell(row.Cells[i + 1], tag, _parts[i], calcs[i], i, sgaDiffers);
                    }
                }

                RefreshSummary(calcs);
            }
            finally
            {
                _binding = was;
            }
        }

        private void FillCell(DataGridViewCell cell, RowTag tag, CostBatchPart part, CostCalculation calc, int index, bool sgaDiffers)
        {
            var e = part.Estimate;
            var a = e.Adjustments;
            cell.ReadOnly = true;
            cell.ToolTipText = "";
            cell.Style.ForeColor = UiStyle.Text;
            cell.Style.BackColor = Color.White;
            cell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
            cell.Style.Font = null;

            void Edit(object? value, bool text = false)
            {
                cell.ReadOnly = false;
                cell.Value = value;
                if (text) cell.Style.Alignment = DataGridViewContentAlignment.MiddleLeft;
            }

            void Show(string value, Color? fore = null)
            {
                cell.Value = value;
                cell.Style.BackColor = ComputedColor;
                if (fore.HasValue) cell.Style.ForeColor = fore.Value;
            }

            var proc = tag.Process.Length > 0 ? FindProcess(e, tag.Process) : null;
            var mode = proc == null ? CostCalcModes.Standard : CostCalculator.ResolveCalcMode(proc);
            if (tag.Kind >= RowKind.ProcCost && tag.Kind <= RowKind.ProcReason && proc == null)
            {
                cell.Value = tag.Kind == RowKind.ProcCost ? "（この品番に無い）" : "";
                cell.Style.BackColor = DisabledColor;
                cell.Style.ForeColor = CostUi.Muted;
                cell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
                if (tag.Kind == RowKind.ProcCost) cell.ToolTipText = "この行とこの列を選んで「選んだ品番に工程を追加」を押すと、この品番に工程を足せます。";
                return;
            }

            switch (tag.Kind)
            {
                case RowKind.PartNumber: Edit(e.PartNumber, true); break;
                case RowKind.PartName: Edit(e.PartName ?? "", true); break;
                case RowKind.LotSize: Edit(CostUi.Input(e.BaseLotSize)); break;
                case RowKind.LotUnit: Edit(e.LotUnit, true); break;
                case RowKind.MaterialName: Edit(e.Material.MaterialName, true); break;
                case RowKind.MaterialPrice:
                    Edit(CostUi.Input(e.Material.BasePricePerKg));
                    if (CostBatch.MaterialPriceDiffers(_parts, part))
                    {
                        cell.Style.BackColor = AmberBack;
                        cell.ToolTipText = "同じ材質「" + e.Material.MaterialName.Trim() + "」で、建値の違う品番があります。";
                    }

                    break;
                case RowKind.InputWeight: Edit(CostUi.Input(e.Material.InputWeightG)); break;
                case RowKind.FinishedWeight: Edit(CostUi.Input(e.FinishedWeightG)); break;
                case RowKind.ScrapWeight: Edit(CostUi.Input(e.Material.ScrapWeightG)); break;
                case RowKind.ScrapPrice: Edit(CostUi.Input(e.Material.ScrapPricePerKg)); break;
                case RowKind.MaterialCost: Show(CostUi.Yen(calc.NetMaterialCost)); break;
                case RowKind.ProcCost:
                    CostBatch.CostByName(e, calc).TryGetValue(tag.Process, out var cost);
                    Show(CostUi.Yen(cost));
                    cell.Style.Font = _bold;
                    break;
                case RowKind.ProcMode:
                    Edit(CostCalcModes.Label(mode));
                    cell.Style.Alignment = DataGridViewContentAlignment.MiddleLeft;
                    break;
                case RowKind.ProcValue:
                    Edit(CostUi.Input(ValueOf(proc!, mode)));
                    cell.ToolTipText = ValueLabel(mode) + "（" + CostCalcModes.Label(mode) + "の方式）";
                    var firstWith = _parts.Select(p => FindProcess(p.Estimate, tag.Process)).First(p => p != null)!;
                    if (CostBatch.ProcessRateDiffers(_parts, tag.Process) && RateKey(proc!) != RateKey(firstWith))
                    {
                        cell.Style.BackColor = AmberBack;
                        cell.ToolTipText += "　この工程の単価・方式が、最初の品番と違います。";
                    }

                    if (mode == CostCalcModes.Standard && proc!.HourlyRate > 0 && Math.Abs(proc.HourlyRate % 100) > 1e-9)
                    {
                        cell.Style.BackColor = AmberBack;
                        cell.ToolTipText += "　賃率は100円単位が自然です（端数があると、逆算で決めた値だと客先に疑われやすくなります）。";
                    }

                    break;
                case RowKind.ProcYield:
                case RowKind.ProcSetup:
                    if (mode == CostCalcModes.Standard)
                    {
                        Edit(CostUi.Input(tag.Kind == RowKind.ProcYield ? proc!.YieldPerHour : proc!.TotalHours));
                    }
                    else
                    {
                        cell.Value = "—";
                        cell.Style.BackColor = DisabledColor;
                        cell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
                    }

                    break;
                case RowKind.ProcReason: Edit(proc!.ChangeReason ?? "", true); break;
                case RowKind.ProcessTotal: Show(CostUi.Yen(calc.TotalProcessCost)); break;
                case RowKind.SgaRate:
                    Edit(CostUi.Input(a.SgaRatePercent));
                    if (sgaDiffers && index > 0 && SgaKey(e) != SgaKey(_parts[0].Estimate))
                    {
                        cell.Style.BackColor = AmberBack;
                        cell.ToolTipText = "先頭の品番と、利管費率か方式が違います。";
                    }

                    break;
                case RowKind.SgaMode:
                    Edit(MarginModes.Label(a.Mode));
                    cell.Style.Alignment = DataGridViewContentAlignment.MiddleLeft;
                    break;
                case RowKind.Freight: Edit(CostUi.Input(e.Logistics.FreightPerBox)); break;
                case RowKind.QtyPerBox: Edit(CostUi.Input(e.Logistics.QtyPerBox)); break;
                case RowKind.Grand:
                    Show(CostUi.Yen(calc.GrandTotalUnitPrice), CostUi.NewAccent);
                    cell.Style.Font = _bold;
                    break;
                case RowKind.ApparentSga:
                    var (rate, alt) = CostBatch.ApparentSgaRate(e, calc);
                    var bad = rate.HasValue && (rate.Value < 5 || rate.Value > 25);
                    var m = a.Mode == MarginModes.Markup ? "外" : "内";
                    var o = a.Mode == MarginModes.Markup ? "内" : "外";
                    Show(rate.HasValue ? (bad ? "▲ " : "") + rate.Value.ToString("0.00", CultureInfo.InvariantCulture) + "% " + m + (alt.HasValue ? " / " + alt.Value.ToString("0.00", CultureInfo.InvariantCulture) + "% " + o : "") : "—",
                        bad ? UiStyle.Danger : CostUi.NewAccent);
                    cell.ToolTipText = "材料費＋加工費（＝見積書の仕入原価）に対して、積み上げ単価が含む利管費率。客先が見積書から逆算して読み取る値。5〜25%が健全。";
                    break;
                case RowKind.Purchase:
                    Edit(CostUi.Input(a.ActualPurchasePrice));
                    cell.ToolTipText = a.ActualPurchasePrice > 0 ? "" : "空欄のときは実態原価 " + CostUi.Yen(calc.ActualTotalCost) + " を使います。";
                    break;
                case RowKind.OldPrice: Edit(CostUi.Input(part.OldUnitPrice)); break;
                case RowKind.Revision:
                    var pct = CostBatch.RevisionPercent(part.OldUnitPrice, calc.GrandTotalUnitPrice);
                    Show(pct.HasValue ? (pct.Value > 0 ? "▲ +" : pct.Value < 0 ? "▼ −" : "± ") + Math.Abs(pct.Value).ToString("0.0", CultureInfo.InvariantCulture) + "%" : "—",
                        pct > 0 ? UiStyle.Danger : pct < 0 ? CostUi.Good : CostUi.Muted);
                    break;
                case RowKind.Target: Edit(CostUi.Input(a.TargetUnitPrice)); cell.Style.Font = _bold; break;
                case RowKind.VsTarget:
                    if (a.TargetUnitPrice > 0)
                    {
                        var diff = calc.GrandTotalUnitPrice - a.TargetUnitPrice;
                        var ok = Math.Abs(diff) < 0.5;
                        Show(ok ? "✓ 整合" : CostUi.Signed(diff), ok ? CostUi.Good : diff > 0 ? UiStyle.Danger : CostUi.Warn);
                    }
                    else
                    {
                        Show("—", CostUi.Muted);
                    }

                    break;
                case RowKind.ReconcileResult:
                    cell.Style.Alignment = DataGridViewContentAlignment.MiddleLeft;
                    if (!_residuals.TryGetValue(part.Id, out var w)) Show("");
                    else if (double.IsNaN(w)) Show("▲ 目標単価を入れてください", UiStyle.Danger);
                    else if (Math.Abs(w) >= 1)
                    {
                        Show("▲ 残差 " + CostUi.Signed(w) + "　前提の見直し", CostUi.Warn);
                        cell.ToolTipText = "残差が1円以上残りました。賃率だけでは辻褄が合いません。出来高・段取の前提を見直してください。";
                    }
                    else Show("✓ 整合済み", CostUi.Good);
                    break;
                case RowKind.ActualMargin:
                    var margin = CostBatch.ActualMargin(e, calc);
                    Show(margin.HasValue ? margin.Value.ToString("0.0", CultureInfo.InvariantCulture) + "%" + (margin.Value >= 15 ? "" : margin.Value >= 5 ? "　△ 低め" : "　▲ 5%未満") : "—",
                        margin == null ? CostUi.Muted : margin >= 15 ? CostUi.Good : margin >= 5 ? CostUi.Warn : UiStyle.Danger);
                    cell.Style.BackColor = InternalColor;
                    break;
            }
        }

        private void RefreshSummary(List<CostCalculation> calcs)
        {
            if (_parts.Count == 0)
            {
                _summary.Text = "品番がありません。「品番を追加」で空の品番を足すか、「取込…」で保存した見積から足してください。";
                _summary.ForeColor = CostUi.Muted;
            }
            else
            {
                var unmatched = _parts.Where((p, i) => p.Estimate.Adjustments.TargetUnitPrice > 0 && Math.Abs(calcs[i].GrandTotalUnitPrice - p.Estimate.Adjustments.TargetUnitPrice) >= 0.5).Count();
                var noTarget = _parts.Count(p => p.Estimate.Adjustments.TargetUnitPrice <= 0);
                var flags = new List<string>();
                if (_parts.Any(p => CostBatch.MaterialPriceDiffers(_parts, p))) flags.Add("建値");
                if (CostBatch.SgaDiffers(_parts)) flags.Add("利管費率");
                var procDiff = CostBatch.ProcessNames(_parts).Count(n => CostBatch.ProcessRateDiffers(_parts, n));
                if (procDiff > 0) flags.Add("工程の単価 " + procDiff + "件");
                _summary.Text = _parts.Count + "品番"
                    + (unmatched > 0 ? "　▲ 目標単価と合わない品番 " + unmatched + "件" : "")
                    + (noTarget > 0 ? "　－ 目標単価が未入力 " + noTarget + "件" : "")
                    + (flags.Count > 0 ? "　▲ 揃っていない：" + string.Join("・", flags) : "");
                _summary.ForeColor = unmatched > 0 || flags.Count > 0 ? CostUi.Warn : UiStyle.Text;
            }

            _detailToggle.Text = _showDetail ? "工程の詳細を隠す" : "工程の詳細を出す";
            _internalToggle.Text = _internalMode ? "閲覧モードにする" : "社内モードに戻す";
            _modeNote.Text = _internalMode
                ? "🔒 社内モード：実利益率を表示中。客先と画面を共有するときは閲覧モードに。"
                : "閲覧モード：実利益率を隠しています。";
            _modeNote.ForeColor = _internalMode ? UiStyle.Danger : CostUi.Muted;
        }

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
            if (_binding || rowIndex < 0 || columnIndex < 1) return;
            var row = _grid.Rows[rowIndex];
            var tag = (RowTag)row.Tag;
            var cell = row.Cells[columnIndex];
            var part = _parts[(int)_grid.Columns[columnIndex].Tag];
            var e = part.Estimate;
            var text = Convert.ToString(cell.Value, CultureInfo.CurrentCulture) ?? "";
            var procs = tag.Process.Length > 0 ? e.Processes.Where(p => p.ProcessName.Trim() == tag.Process).ToList() : new List<CostProcessRow>();

            switch (tag.Kind)
            {
                case RowKind.PartNumber: e.PartNumber = text.Trim(); Changed(); return;
                case RowKind.PartName: e.PartName = text.Trim(); Changed(); return;
                case RowKind.LotUnit: e.LotUnit = text.Trim(); Changed(); return;
                case RowKind.MaterialName: e.Material.MaterialName = text.Trim(); Changed(); return;
                case RowKind.ProcReason:
                    foreach (var p in procs) p.ChangeReason = text.Trim().Length > 0 ? text : null;
                    Changed();
                    return;
                case RowKind.ProcMode:
                    var mode = CostCalcModes.All.FirstOrDefault(m => CostCalcModes.Label(m) == text) ?? CostCalcModes.Standard;
                    foreach (var p in procs)
                    {
                        p.CalcMode = mode;
                        if (mode != CostCalcModes.Direct) p.IsDirectInput = false;
                    }

                    Changed();
                    return;
                case RowKind.SgaMode:
                    e.Adjustments.SgaCalcMode = text == MarginModes.Label(MarginModes.Margin) ? MarginModes.Margin : MarginModes.Markup;
                    Changed();
                    return;
            }

            if (!CostUi.TryParse(text, out var v))
            {
                cell.ErrorText = "数字で入力してください。";
                return;
            }

            cell.ErrorText = "";
            var n = v ?? 0;
            switch (tag.Kind)
            {
                case RowKind.LotSize: e.BaseLotSize = n; break;
                case RowKind.MaterialPrice: e.Material.BasePricePerKg = n; break;
                case RowKind.InputWeight: e.Material.InputWeightG = n; break;
                case RowKind.FinishedWeight: e.FinishedWeightG = n; break;
                case RowKind.ScrapWeight: e.Material.ScrapWeightG = n; break;
                case RowKind.ScrapPrice: e.Material.ScrapPricePerKg = n; break;
                case RowKind.ProcValue:
                    foreach (var p in procs)
                    {
                        switch (CostCalculator.ResolveCalcMode(p))
                        {
                            case CostCalcModes.Kg: p.KgPrice = n; break;
                            case CostCalcModes.Lump: p.LumpSumPrice = n; break;
                            case CostCalcModes.Direct: p.DirectProcessingCost = n; break;
                            default: p.HourlyRate = n; break;
                        }
                    }

                    break;
                case RowKind.ProcYield: foreach (var p in procs) p.YieldPerHour = n; break;
                case RowKind.ProcSetup: foreach (var p in procs) p.TotalHours = n; break;
                case RowKind.SgaRate: e.Adjustments.SgaRatePercent = n; break;
                case RowKind.Freight: e.Logistics.FreightPerBox = n; break;
                case RowKind.QtyPerBox: e.Logistics.QtyPerBox = n; break;
                case RowKind.Purchase: e.Adjustments.ActualPurchasePrice = n; break;
                case RowKind.OldPrice: part.OldUnitPrice = v > 0 ? v : null; break;
                case RowKind.Target: e.Adjustments.TargetUnitPrice = n; break;
                default: return;
            }

            Changed();
        }

        private void Changed(bool rebuild = false)
        {
            _residuals.Clear();
            _bar.MarkDirty();
            QueueRefresh(rebuild);
        }

        // ─── 操作 ───────────────────────────────────────────────────────────
        private void EndGridEdit()
        {
            if (_grid.IsCurrentCellInEditMode) _grid.EndEdit();
        }

        private int? SelectedPart(bool quiet = false)
        {
            var cell = _grid.CurrentCell;
            if (cell != null && cell.ColumnIndex >= 1 && _grid.Columns[cell.ColumnIndex].Tag is int i && i < _parts.Count) return i;
            if (!quiet) MessageBox.Show(this, "表の中で、対象の品番の列（どの行でも可）を選んでから押してください。", "品番を選ぶ", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return null;
        }

        private string? SelectedProcess()
        {
            var cell = _grid.CurrentCell;
            var tag = cell == null ? null : (RowTag)_grid.Rows[cell.RowIndex].Tag;
            if (tag != null && tag.Process.Length > 0) return tag.Process;
            MessageBox.Show(this, "表の中で、対象の工程の行（工程名・方式・単価などの行）を選んでから押してください。", "工程を選ぶ", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return null;
        }

        private bool TryAdd(CostBatchPart part)
        {
            try
            {
                _parts = CostBatch.AddPart(_parts, part);
                return true;
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(this, ex.Message, "品番を追加", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
        }

        private void AddBlankPart()
        {
            EndGridEdit();
            if (!TryAdd(CostBatch.NewBlankPart(DateTime.Today))) return;
            _bar.MarkDirty();
            Rebuild();
        }

        private void ImportPart()
        {
            EndGridEdit();
            if (_parts.Count >= CostBatch.MaxParts)
            {
                MessageBox.Show(this, "品番は最大" + CostBatch.MaxParts + "件までです。", "取込", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var sources = CostImport.SourcesFor(CostScenarioKinds.Batch, _services.Db.ListCostScenarios());
            if (sources.Count == 0)
            {
                MessageBox.Show(this, "取り込める見積がありません。新旧比較か複数Lot見積を保存すると、ここから取り込めます。", "取込", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (var dlg = new CostImportPickerForm(sources, "選んだ見積を、品番として右端に1件足します。新旧比較の新単価を選ぶと、その旧単価も「旧単価（参照）」に入ります。今の品番は変わりません。"))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Selected == null) return;
                var part = CostBatch.PartFrom(dlg.Selected);
                CostJson.Normalize(part.Estimate);
                if (!TryAdd(part)) return;
                _bar.MarkDirty();
                Rebuild();
            }
        }

        private void RemovePart()
        {
            EndGridEdit();
            var i = SelectedPart();
            if (i == null) return;
            var e = _parts[i.Value].Estimate;
            var label = e.PartNumber.Trim().Length > 0 ? e.PartNumber.Trim() : "品番" + (i.Value + 1);
            var ok = MessageBox.Show(this, "品番「" + label + "」を、この比較から外します。入力した材料・工程・単価も消えます（保存データの他の品番は変わりません）。外しますか？",
                "品番の削除", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (ok != DialogResult.Yes) return;
            _residuals.Remove(_parts[i.Value].Id);
            _parts.RemoveAt(i.Value);
            _bar.MarkDirty();
            Rebuild();
        }

        private void ReconcileSelected()
        {
            EndGridEdit();
            var i = SelectedPart();
            if (i == null) return;
            Reconcile(new[] { i.Value });
        }

        private void ReconcileAll()
        {
            EndGridEdit();
            if (_parts.Count == 0) return;
            Reconcile(Enumerable.Range(0, _parts.Count).ToList());
        }

        private void Reconcile(IReadOnlyList<int> indexes)
        {
            foreach (var i in indexes)
            {
                var (part, residual) = CostBatch.ReconcileAll(new[] { _parts[i] })[0];
                _parts[i] = part;
                _residuals[part.Id] = residual;
            }

            _bar.MarkDirty();
            Fill();
        }

        private void AddProcessAll()
        {
            EndGridEdit();
            if (_parts.Count == 0)
            {
                MessageBox.Show(this, "先に品番を足してください。", "工程を全品番に追加", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var name = CostPrompt.Show(this, "工程を全品番に追加", "全品番に追加する工程名を入力してください。", "", "追加", "工程名を入力してください。");
            if (name == null) return;
            _parts = CostBatch.AddProcessToAll(_parts, name);
            _bar.MarkDirty();
            Rebuild();
        }

        private void AddProcessToSelected()
        {
            EndGridEdit();
            var cell = _grid.CurrentCell;
            var tag = cell == null ? null : (RowTag)_grid.Rows[cell.RowIndex].Tag;
            var i = SelectedPart(quiet: true);
            if (tag == null || tag.Process.Length == 0 || i == null)
            {
                MessageBox.Show(this, "表の中で、足したい工程の行と、足す先の品番の列が交わるセル（「（この品番に無い）」のセル）を選んでから押してください。",
                    "工程を選ぶ", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (FindProcess(_parts[i.Value].Estimate, tag.Process) != null)
            {
                MessageBox.Show(this, "この品番には、工程「" + tag.Process + "」がもうあります。", "工程を追加", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _parts = CostBatch.AddProcessToPart(_parts, _parts[i.Value].Id, tag.Process);
            _residuals.Clear();
            _bar.MarkDirty();
            Rebuild();
        }

        private void RemoveProcessAll()
        {
            EndGridEdit();
            var name = SelectedProcess();
            if (name == null) return;
            var ok = MessageBox.Show(this, "工程「" + name + "」を、全品番から消します。各品番のこの工程の方式・単価・出来高・段取も消えます。消しますか？",
                "工程の削除", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (ok != DialogResult.Yes) return;
            _parts = CostBatch.RemoveProcessFromAll(_parts, name);
            _residuals.Clear();
            _bar.MarkDirty();
            Rebuild();
        }

        private bool ConfirmAlign(string what)
        {
            if (_parts.Count < 2)
            {
                MessageBox.Show(this, "揃えるには、品番が2件以上必要です。", "揃える", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }

            return MessageBox.Show(this, what + "\r\n揃えると、元の値は残りません。揃えますか？", "揃える", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        private void AlignMaterialPrice()
        {
            EndGridEdit();
            if (!ConfirmAlign("同じ材質の品番の材料建値を、その材質で最初（左）の品番の値に揃えます（材質の違う品番・材質が空欄の品番は変えません）。")) return;
            _parts = CostBatch.AlignMaterialPrice(_parts);
            Changed();
        }

        private void AlignSga()
        {
            EndGridEdit();
            if (!ConfirmAlign("全品番の利管費率と方式（外掛け・内掛け）を、先頭（左端）の品番に揃えます。")) return;
            _parts = CostBatch.AlignSga(_parts);
            Changed();
        }

        private void AlignProcessRate()
        {
            EndGridEdit();
            var name = SelectedProcess();
            if (name == null) return;
            if (!ConfirmAlign("工程「" + name + "」の方式・単価・出来高・段取を、この工程を持つ最初（左）の品番に揃えます。")) return;
            _parts = CostBatch.AlignProcessRate(_parts, name);
            Changed();
        }

        private void ToggleDetail()
        {
            EndGridEdit();
            _showDetail = !_showDetail;
            Rebuild();
        }

        private void ToggleInternal()
        {
            EndGridEdit();
            _internalMode = !_internalMode;
            Rebuild();
        }

        // ─── 新規・開く ─────────────────────────────────────────────────────
        private string DefaultName()
        {
            var group = _supplierGroup.Text.Trim();
            var pn = _parts.Select(p => p.Estimate.PartNumber.Trim()).FirstOrDefault(s => s.Length > 0);
            var head = group.Length > 0 ? group : pn ?? "品番なし";
            return head + "　複数品番" + _parts.Count + "件　" + DateTime.Today.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        }

        private void LoadSheet(CostScenario? scenario, IEnumerable<CostBatchPart> parts, string? supplierGroup)
        {
            _parts = parts.Select(p =>
            {
                var c = p.Clone();
                CostJson.Normalize(c.Estimate);
                return c;
            }).ToList();
            _residuals.Clear();
            _binding = true;
            try
            {
                _supplierGroup.Text = supplierGroup ?? "";
            }
            finally
            {
                _binding = false;
            }

            Rebuild();
            _bar.Bind(scenario);
        }

        /// <summary>保存データを開く（案件画面から）。開けない中身なら偽。</summary>
        public bool OpenSaved(CostScenario scenario)
        {
            if (scenario.Kind != CostScenarioKinds.Batch || !scenario.CanOpen) return false;
            LoadSheet(scenario, scenario.Data.BatchParts!, scenario.Data.SupplierGroup);
            return true;
        }

        /// <summary>白紙の複数品番同時比較に、ひも付け先を入れておく。見積詳細から作るときは、その品番を1件目（基準）に置く。</summary>
        public void PresetNew(CostOrigin origin)
        {
            if (origin.PartNumber.Length > 0 && _parts.Count == 0)
            {
                var part = CostBatch.NewBlankPart(DateTime.Today);
                part.Estimate.PartNumber = origin.PartNumber;
                part.Estimate.PartName = origin.PartName;
                _parts = CostBatch.AddPart(_parts, part);
                Rebuild();
            }

            _bar.PresetLink(origin.ProjectId, origin.AnkenId);
        }

        private void NewSheet()
        {
            EndGridEdit();
            if (!_bar.ConfirmLeave()) return;
            LoadSheet(null, new List<CostBatchPart>(), null);
        }

        private void OpenSheet()
        {
            EndGridEdit();
            if (!_bar.ConfirmLeave()) return;
            var s = _bar.PickScenario();
            if (s == null) return;
            LoadSheet(s, s.Data.BatchParts ?? new List<CostBatchPart>(), s.Data.SupplierGroup);
        }
    }
}
