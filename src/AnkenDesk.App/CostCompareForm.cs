using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Printing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>
    /// 閉じる・別の画面へ移る前に、保存していない入力を本人に確かめる画面。続けてよければ真。
    /// </summary>
    internal interface ILeaveConfirm
    {
        bool ConfirmLeave();
    }

    /// <summary>
    /// 見積の新旧比較（EstiCompareの「新旧見開き調整」と「比較結果」の移植。AIの機能は除く）。
    /// 旧単価と新単価の原価内訳を並べて入力し、自動補正・転記・逆算をして、差額と指標を見る。
    /// 保存はDB（cost_scenario）。Excel出力と印刷もここから行う。
    /// </summary>
    internal sealed class CostCompareForm : Form, ILeaveConfirm, ICostScenarioView
    {
        private readonly AppServices _services;
        private readonly TextBox _name = new TextBox();
        private readonly TextBox _notes = new TextBox();
        private readonly ComboBox _project = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly Label _state = new Label();
        private readonly TextBox _partNumber = new TextBox();
        private readonly TextBox _partName = new TextBox();
        private readonly TextBox _material = new TextBox();
        private readonly TextBox _inputWeight = CostUi.NumberBox(90);
        private readonly TextBox _finishedWeight = CostUi.NumberBox(90);
        private readonly Label _kpi = new Label();
        private readonly TabControl _tabs = new TabControl();
        private readonly SplitContainer _split = new SplitContainer();
        private readonly Label _priceSummary = new Label();
        private readonly ListView _diff = new ListView { View = View.Details, FullRowSelect = true, GridLines = true };
        private readonly TextBox _mail = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, ReadOnly = true };
        private CostSidePanel _oldPanel = null!;
        private CostSidePanel _newPanel = null!;
        private CostScenario? _scenario;
        private bool _dirty;
        private bool _binding;
        private long? _ankenId;
        private CostQuoteLink _quoteLink = null!;

        public CostCompareForm(AppServices services)
        {
            _services = services;
            UiStyle.Apply(this);
            Text = "見積の新旧比較（原価内訳）";
            ClientSize = new Size(1320, 860);
            MinimumSize = new Size(1000, 640);

            var today = DateTime.Today;
            var oldEst = CostEstimate.CreateEmpty(today);
            var newEst = CostEstimate.CreateEmpty(today);
            BuildPanels(oldEst, newEst);

            var top = BuildTop();
            var common = BuildCommon();
            _kpi.Dock = DockStyle.Top;
            _kpi.Height = 58;
            _kpi.Padding = new Padding(12, 6, 12, 0);
            _kpi.Font = new Font("BIZ UDPGothic", 11F, FontStyle.Bold);
            _kpi.BackColor = Color.White;

            _tabs.Dock = DockStyle.Fill;
            var input = new TabPage("入力・調整（新旧見開き）");
            input.Controls.Add(_split);
            _tabs.TabPages.Add(input);
            _tabs.TabPages.Add(BuildResultTab());
            _tabs.SelectedIndexChanged += (s, e) => RefreshResult();

            Controls.Add(_tabs);
            Controls.Add(_kpi);
            Controls.Add(common);
            Controls.Add(top);

            LoadProjects(null);
            BindCommon();
            RefreshAll();
            SetDirty(false);
            Shown += (s, e) => _split.SplitterDistance = Math.Max(200, _split.Width / 2);
        }

        // ─── 組み立て ───────────────────────────────────────────────────────
        private void BuildPanels(CostEstimate oldEst, CostEstimate newEst)
        {
            _split.Dock = DockStyle.Fill;
            _split.Orientation = Orientation.Vertical;
            _split.SplitterWidth = 6;
            _oldPanel = new CostSidePanel(false, oldEst, () => _newPanel.Estimate) { Dock = DockStyle.Fill };
            _newPanel = new CostSidePanel(true, newEst, () => _oldPanel.Estimate) { Dock = DockStyle.Fill };
            _oldPanel.Changed += (s, e) => OnSideChanged(_oldPanel);
            _newPanel.Changed += (s, e) => OnSideChanged(_newPanel);
            _split.Panel1.Controls.Add(_oldPanel);
            _split.Panel2.Controls.Add(_newPanel);
        }

        private Control BuildTop()
        {
            var top = new Panel { Dock = DockStyle.Top, Height = 192, Padding = new Padding(12, 8, 12, 0) };
            top.Controls.Add(new Label { Text = "見積の新旧比較（原価内訳）", Font = new Font("BIZ UDPGothic", 18F, FontStyle.Bold), Left = 12, Top = 6, Width = 460, Height = 40 });
            _state.SetBounds(480, 14, 700, 28);
            _state.Font = new Font("BIZ UDPGothic", 11F, FontStyle.Bold);
            top.Controls.Add(_state);

            top.Controls.Add(new Label { Text = "保存名", Left = 12, Top = 56, Width = 70, Height = 28 });
            _name.SetBounds(84, 52, 300, 30);
            _name.TextChanged += (s, e) => { if (!_binding) SetDirty(true); };
            top.Controls.Add(_name);
            top.Controls.Add(new Label { Text = "営業案件", Left = 396, Top = 56, Width = 80, Height = 28 });
            _project.SetBounds(478, 52, 330, 30);
            _project.SelectedIndexChanged += (s, e) => { if (!_binding) SetDirty(true); };
            top.Controls.Add(_project);
            top.Controls.Add(new Label { Text = "メモ", Left = 820, Top = 56, Width = 50, Height = 28 });
            _notes.SetBounds(870, 52, 200, 30);
            _notes.TextChanged += (s, e) => { if (!_binding) SetDirty(true); };
            top.Controls.Add(_notes);
            _quoteLink = new CostQuoteLink(_services) { Left = 12, Top = 90 };
            _quoteLink.Changed += (s, e) => OnQuoteLinkChanged();
            top.Controls.Add(_quoteLink);

            var x = 12;
            void Add(string text, bool primary, int width, Action action, string tip)
            {
                var b = UiStyle.CreateButton(text, primary, width);
                b.SetBounds(x, 138, width, UiStyle.ButtonHeight);
                b.Click += (s, e) => action();
                new ToolTip().SetToolTip(b, tip);
                top.Controls.Add(b);
                x += width + 8;
            }

            Add("新規", false, 90, NewScenario, "白紙の新旧比較を始めます。");
            Add("保存一覧から開く…", false, 190, OpenScenario, "保存した新旧比較を一覧から選んで開きます（削除も一覧から）。");
            Add("保存", true, 100, () => Save(false), "今の内容を保存します。開いている保存データがあれば上書きします。");
            Add("別名で保存", false, 130, () => Save(true), "今の内容を、新しい保存データとして保存します。");
            Add("Excelに出力", false, 140, ExportExcel, "新旧見積書・旧単価明細・新単価明細・新旧比較サマリーの4シートを書き出します。");
            Add("印刷…", false, 100, Print, "旧単価・新単価の見積書（客先提示用の内訳）を印刷します。社内用の値（仕入実費・実態値）は印刷しません。");
            return top;
        }

        private Control BuildCommon()
        {
            var p = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Color.FromArgb(236, 238, 234) };
            var x = 12;
            void Field(string label, Control box, int labelWidth, int width)
            {
                p.Controls.Add(new Label { Text = label, Left = x, Top = 14, Width = labelWidth, Height = 24, Font = new Font("BIZ UDPGothic", 10.5F, FontStyle.Bold) });
                x += labelWidth;
                box.SetBounds(x, 9, width, 30);
                p.Controls.Add(box);
                x += width + 14;
            }

            Field("品番", _partNumber, 46, 150);
            Field("品名", _partName, 46, 150);
            Field("材質・規格", _material, 92, 140);
            Field("投入量 g", _inputWeight, 80, 80);
            Field("完成重量 g", _finishedWeight, 90, 80);
            p.Controls.Add(new Label { Text = "（新旧共通）", Left = x, Top = 14, Width = 110, Height = 24, ForeColor = CostUi.Muted });

            _partNumber.TextChanged += (s, e) => SetCommon(est => est.PartNumber = _partNumber.Text.Trim());
            _partName.TextChanged += (s, e) => SetCommon(est => est.PartName = _partName.Text.Trim());
            _material.TextChanged += (s, e) => SetCommon(est => est.Material.MaterialName = _material.Text.Trim());
            _inputWeight.TextChanged += (s, e) => SetCommonNumber(_inputWeight, (est, v) => est.Material.InputWeightG = v);
            _finishedWeight.TextChanged += (s, e) => SetCommonNumber(_finishedWeight, (est, v) => est.FinishedWeightG = v);
            return p;
        }

        private TabPage BuildResultTab()
        {
            var page = new TabPage("比較結果");
            _priceSummary.Dock = DockStyle.Top;
            _priceSummary.Height = 96;
            _priceSummary.Padding = new Padding(12, 8, 12, 0);
            _priceSummary.Font = new Font("BIZ UDPGothic", 12F, FontStyle.Bold);

            _diff.Dock = DockStyle.Fill;
            _diff.Columns.Add("項目", 230);
            _diff.Columns.Add("内容", 220);
            _diff.Columns.Add("旧単価", 120, HorizontalAlignment.Right);
            _diff.Columns.Add("新単価", 120, HorizontalAlignment.Right);
            _diff.Columns.Add("差額", 120, HorizontalAlignment.Right);
            _diff.Columns.Add("増減率", 100, HorizontalAlignment.Right);
            _diff.Columns.Add("補足", 320);

            var mailPanel = new Panel { Dock = DockStyle.Bottom, Height = 250, Padding = new Padding(12, 6, 12, 8) };
            var mailHead = new Panel { Dock = DockStyle.Top, Height = 48 };
            mailHead.Controls.Add(new Label { Text = "価格交渉の確認メール（下書き・定型文。送信はしません）", Left = 0, Top = 12, Width = 560, Height = 26, Font = new Font("BIZ UDPGothic", 11F, FontStyle.Bold) });
            var copy = UiStyle.CreateButton("下書きをコピー", false, 170);
            copy.SetBounds(570, 4, 170, UiStyle.ButtonHeight);
            copy.Click += (s, e) =>
            {
                Clipboard.SetText(_mail.Text);
                MessageBox.Show(this, "下書きをクリップボードにコピーしました。宛先・社名・本文を確かめてから使ってください。", "コピー", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            mailHead.Controls.Add(copy);
            _mail.Dock = DockStyle.Fill;
            mailPanel.Controls.Add(_mail);
            mailPanel.Controls.Add(mailHead);

            var diffPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 0, 12, 0) };
            diffPanel.Controls.Add(_diff);
            diffPanel.Controls.Add(new Label { Text = "内訳の対照表（工程は番号で照合。新単価に無い旧の工程は「削除」）", Dock = DockStyle.Top, Height = 28, ForeColor = CostUi.Muted });

            page.Controls.Add(diffPanel);
            page.Controls.Add(mailPanel);
            page.Controls.Add(_priceSummary);
            return page;
        }

        // ─── 共通諸元 ───────────────────────────────────────────────────────
        private void SetCommon(Action<CostEstimate> set)
        {
            if (_binding) return;
            set(_oldPanel.Estimate);
            set(_newPanel.Estimate);
            RefreshAll();
            SetDirty(true);
        }

        private void SetCommonNumber(TextBox box, Action<CostEstimate, double> set)
        {
            if (_binding) return;
            if (!CostUi.TryParse(box.Text, out var v))
            {
                CostUi.MarkInvalid(box, true);
                return;
            }

            CostUi.MarkInvalid(box, false);
            SetCommon(est => set(est, v ?? 0));
        }

        private void BindCommon()
        {
            _binding = true;
            try
            {
                var e = _newPanel.Estimate;
                _partNumber.Text = e.PartNumber;
                _partName.Text = e.PartName ?? "";
                _material.Text = e.Material.MaterialName;
                _inputWeight.Text = CostUi.Input(e.Material.InputWeightG);
                _finishedWeight.Text = CostUi.Input(e.FinishedWeightG);
            }
            finally
            {
                _binding = false;
            }
        }

        // ─── 表示の更新 ─────────────────────────────────────────────────────
        private void OnSideChanged(CostSidePanel side)
        {
            // 新単価の工程の「旧との不一致」は、旧単価が変わっても更新する。
            var other = side == _oldPanel ? _newPanel : _oldPanel;
            other.RefreshComputed();
            RefreshKpi();
            if (_tabs.SelectedIndex == 1) RefreshResult();
            SetDirty(true);
        }

        private void RefreshAll()
        {
            _oldPanel.RefreshComputed();
            _newPanel.RefreshComputed();
            RefreshKpi();
            RefreshResult();
        }

        private void RefreshKpi()
        {
            var m = new CostComparisonMetrics(_oldPanel.Estimate, _newPanel.Estimate);
            var floor = m.NewSellFloor.HasValue
                ? "新売値の下限（仕入×外掛け" + CostComparisonMetrics.SellFloorMarkup.ToString("0", CultureInfo.InvariantCulture) + "%） " + CostUi.Yen(m.NewSellFloor.Value)
                    + (m.NewSellFloorGap.HasValue ? (m.NewSellFloorGap.Value < 0 ? "　▲ 下回る " : "　○ 上回る ") + CostUi.Signed(m.NewSellFloorGap.Value) : "")
                : "新売値の下限 —";
            _kpi.Text = "仕入比 " + Ratio(m.PurchaseRatio) + "（" + CostUi.Signed(m.PurchaseDiff) + "）　売値比 " + Ratio(m.SellRatio) + "（" + CostUi.Signed(m.SellDiff) + "）　"
                + "見積単価 " + CostUi.Yen(m.OldPrice) + " → " + CostUi.Yen(m.NewPrice) + "（" + CostUi.Signed(m.PriceDelta) + "）\r\n"
                + floor + (m.SgaWarning ? "　▲ 利管費率が不自然な範囲（5%未満・30%超）の列があります。賃率だけでなく、出来高・段取の前提も見直してください" : "");
            _kpi.ForeColor = m.SgaWarning || (m.NewSellFloorGap ?? 0) < 0 ? UiStyle.Danger : UiStyle.Text;
        }

        private static string Ratio(double? r) => r.HasValue ? "×" + r.Value.ToString("0.000", CultureInfo.InvariantCulture) : "—";

        private void RefreshResult()
        {
            var o = _oldPanel.Estimate;
            var n = _newPanel.Estimate;
            var m = new CostComparisonMetrics(o, n);
            _priceSummary.Text = "旧の見積単価 " + CostUi.Yen(m.OldPrice) + "　→　新の見積単価 " + CostUi.Yen(m.NewPrice) + "\r\n"
                + "改定差額 " + CostUi.Signed(m.PriceDelta) + "（" + (m.PricePercent >= 0 ? "+" : "") + m.PricePercent.ToString("0.00", CultureInfo.InvariantCulture) + "%）　"
                + (m.PriceDelta > 0 ? "▲ 値上げ" : m.PriceDelta < 0 ? "▼ 値下げ" : "± 変化なし");

            _diff.BeginUpdate();
            _diff.Items.Clear();
            foreach (var r in CostComparison.DiffTable(o, n))
            {
                var label = r.Index.HasValue ? "#" + r.Index.Value + " " + r.Name : r.Name;
                var item = new ListViewItem(new[]
                {
                    label, r.Detail, CostUi.Yen(r.OldValue), CostUi.Yen(r.NewValue), CostUi.Signed(r.Diff), r.PercentText, r.Note,
                });
                if (r.Kind == "process-total" || r.Kind == "material" || r.Kind == "other") item.Font = new Font(_diff.Font, FontStyle.Bold);
                _diff.Items.Add(item);
            }

            _diff.EndUpdate();
            _mail.Text = CostComparison.DraftNegotiationMail(o, n).Replace("\n", "\r\n");
        }

        private void SetDirty(bool dirty)
        {
            _dirty = dirty;
            var where = _scenario == null ? "未保存の新しい比較" : "保存データ「" + _scenario.Name + "」（更新 " + _scenario.UpdatedAt.ToLocalTime().ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture) + "）";
            _state.Text = (dirty ? "● 保存していない変更があります　" : "○ 保存済み　") + where;
            _state.ForeColor = dirty ? UiStyle.Danger : CostUi.Good;
            if (_scenario == null && !dirty) _state.Text = "○ 新しい比較（まだ保存していません）";
        }

        // ─── 営業案件 ───────────────────────────────────────────────────────
        private sealed class ProjectItem
        {
            public ProjectItem(SalesProject? project) => Project = project;

            public SalesProject? Project { get; }

            public override string ToString() => Project == null ? "（ひも付けない）"
                : (Project.CustomerName.Length > 0 ? Project.CustomerName + "　" : "") + Project.Name + (Project.IsClosed ? "（完了）" : "");
        }

        private void LoadProjects(Guid? selected)
        {
            _binding = true;
            try
            {
                _project.Items.Clear();
                _project.Items.Add(new ProjectItem(null));
                var projects = _services.Db.ListSalesProjects();
                foreach (var p in projects.Where(p => !p.IsClosed || p.Id == selected).OrderBy(p => p.CustomerName).ThenBy(p => p.Name))
                {
                    _project.Items.Add(new ProjectItem(p));
                }

                _project.SelectedIndex = 0;
                if (selected.HasValue)
                {
                    for (var i = 1; i < _project.Items.Count; i++)
                    {
                        if (((ProjectItem)_project.Items[i]).Project!.Id == selected.Value) _project.SelectedIndex = i;
                    }
                }
            }
            finally
            {
                _binding = false;
            }
        }

        // 見積のひも付け（保存すると反映）。表示の欄も合わせる。
        private void SetAnkenLink(long? ankenId)
        {
            _ankenId = ankenId;
            _quoteLink.SetAnken(ankenId);
        }

        // 「見積を選ぶ…」「外す」。選んだ見積が営業案件に入っていて、営業案件の欄が空なら、その案件も入れる。
        private void OnQuoteLinkChanged()
        {
            _ankenId = _quoteLink.AnkenId;
            if (_ankenId.HasValue && _quoteLink.PickedProjectId.HasValue && SelectedProjectId == null) LoadProjects(_quoteLink.PickedProjectId);
            SetDirty(true);
        }

        private Guid? SelectedProjectId => (_project.SelectedItem as ProjectItem)?.Project?.Id;

        // ─── 保存・開く ─────────────────────────────────────────────────────
        public bool ConfirmLeave()
        {
            if (!_dirty) return true;
            var r = MessageBox.Show(this, "新旧比較に、保存していない変更があります。保存しますか？\r\n\r\n「はい」保存してから移る／「いいえ」保存せずに移る（変更は消えます）／「キャンセル」この画面に留まる",
                "保存していない変更", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button3);
            if (r == DialogResult.Cancel) return false;
            if (r == DialogResult.Yes) return Save(false);
            return true;
        }

        /// <summary>保存データを開く（案件画面から）。開けない中身なら偽。</summary>
        public bool OpenSaved(CostScenario scenario)
        {
            if (scenario.Kind != CostScenarioKinds.Compare || !scenario.CanOpen) return false;
            LoadScenario(scenario, scenario.Data.OldEstimate!, scenario.Data.NewEstimate!);
            return true;
        }

        /// <summary>白紙の新旧比較に、ひも付け先と品番・品名を入れておく（案件画面・見積詳細から作るとき）。新旧の両方に入れる。</summary>
        public void PresetNew(CostOrigin origin)
        {
            SetAnkenLink(origin.AnkenId);
            foreach (var est in new[] { _oldPanel.Estimate, _newPanel.Estimate })
            {
                if (origin.PartNumber.Length > 0) est.PartNumber = origin.PartNumber;
                if (origin.PartName.Length > 0) est.PartName = origin.PartName;
            }

            LoadProjects(origin.ProjectId);
            BindCommon();
            RefreshAll();
            SetDirty(_dirty);
        }

        private void NewScenario()
        {
            if (!ConfirmLeave()) return;
            var today = DateTime.Today;
            LoadScenario(null, CostEstimate.CreateEmpty(today), CostEstimate.CreateEmpty(today));
        }

        private void OpenScenario()
        {
            if (!ConfirmLeave()) return;
            using (var dlg = new CostScenarioLibraryForm(_services, CostScenarioKinds.Compare))
            {
                var result = dlg.ShowDialog(this);
                if (_scenario != null && _services.Db.GetCostScenario(_scenario.Id) == null)
                {
                    // 開いていた保存データを一覧で削除した：画面の内容は残し、まだ保存していない比較として扱う。
                    _scenario = null;
                    SetAnkenLink(null);
                    SetDirty(true);
                }

                if (result != DialogResult.OK || dlg.Selected == null) return;
                var s = dlg.Selected;
                if (s.IsDamaged || s.Data.OldEstimate == null || s.Data.NewEstimate == null)
                {
                    MessageBox.Show(this, "この保存データは中身を読めないため、開けません。", "開けない", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                LoadScenario(s, s.Data.OldEstimate, s.Data.NewEstimate);
            }
        }

        private void LoadScenario(CostScenario? scenario, CostEstimate oldEst, CostEstimate newEst)
        {
            _scenario = scenario;
            SetAnkenLink(scenario?.AnkenId);
            _oldPanel.Estimate = CostJson.Normalize(oldEst.Clone());
            _newPanel.Estimate = CostJson.Normalize(newEst.Clone());
            _binding = true;
            try
            {
                _name.Text = scenario?.Name ?? "";
                _notes.Text = scenario?.Notes ?? "";
            }
            finally
            {
                _binding = false;
            }

            LoadProjects(scenario?.ProjectId);
            BindCommon();
            RefreshAll();
            SetDirty(false);
        }

        private string DefaultName()
        {
            var pn = _newPanel.Estimate.PartNumber.Trim();
            return (pn.Length > 0 ? pn : "品番なし") + "　新旧比較　" + DateTime.Today.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        }

        /// <summary>保存する。保存できたら真。</summary>
        private bool Save(bool asNew)
        {
            var name = _name.Text.Trim();
            if (name.Length == 0 || (asNew && _scenario != null && name == _scenario.Name))
            {
                var suggested = name.Length == 0 ? DefaultName() : name + "（コピー）";
                var answer = Prompt(asNew ? "別名で保存" : "保存", "保存名を入力してください。", suggested);
                if (answer == null) return false;
                name = answer;
            }

            var data = CostScenarioData.ForCompare(_oldPanel.Estimate.Clone(), _newPanel.Estimate.Clone());
            try
            {
                CostScenario saved;
                if (_scenario == null || asNew)
                {
                    saved = _services.Db.AddCostScenario(CostScenarioKinds.Compare, name, _notes.Text, data, SelectedProjectId, _ankenId, DateTimeOffset.Now);
                }
                else
                {
                    saved = _services.Db.UpdateCostScenario(_scenario.Id, _scenario.Revision, name, _notes.Text, data, SelectedProjectId, _ankenId, DateTimeOffset.Now);
                }

                _scenario = saved;
                SetAnkenLink(saved.AnkenId);
                _binding = true;
                try
                {
                    _name.Text = saved.Name;
                }
                finally
                {
                    _binding = false;
                }

                SetDirty(false);
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is IOException)
            {
                MessageBox.Show(this, "保存できませんでした。\r\n" + ex.Message, "保存できない", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }

        private string? Prompt(string title, string text, string value)
        {
            using (var f = new Form())
            {
                UiStyle.Apply(f);
                f.Text = title;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MinimizeBox = false;
                f.MaximizeBox = false;
                f.ClientSize = new Size(520, 170);
                f.Controls.Add(new Label { Text = text, Left = 16, Top = 16, Width = 480, Height = 26 });
                var box = new TextBox { Left = 16, Top = 50, Width = 488, Text = value };
                f.Controls.Add(box);
                var ok = UiStyle.CreateButton("保存", true, 120);
                ok.SetBounds(254, 110, 120, UiStyle.ButtonHeight);
                ok.DialogResult = DialogResult.OK;
                var cancel = UiStyle.CreateButton("キャンセル", false, 120);
                cancel.SetBounds(384, 110, 120, UiStyle.ButtonHeight);
                cancel.DialogResult = DialogResult.Cancel;
                f.Controls.Add(ok);
                f.Controls.Add(cancel);
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                while (f.ShowDialog(this) == DialogResult.OK)
                {
                    if (box.Text.Trim().Length > 0) return box.Text.Trim();
                    MessageBox.Show(f, "保存名を入力してください。", title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }

                return null;
            }
        }

        // ─── 出力 ───────────────────────────────────────────────────────────
        private void ExportExcel()
        {
            var o = _oldPanel.Estimate;
            var n = _newPanel.Estimate;
            using (var dlg = new SaveFileDialog
            {
                Title = "新旧比較をExcelに出力",
                Filter = "Excelブック (*.xlsx)|*.xlsx",
                FileName = CostEstimateExcel.FileName(o, n, DateTime.Today),
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                OverwritePrompt = true,
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    CostEstimateExcel.Save(dlg.FileName, o, n);
                    MessageBox.Show(this, "Excelに出力しました。\r\n" + dlg.FileName + "\r\n\r\n「旧単価明細」「新単価明細」には社内用の値（実際建値・実態加工費・仕入実費）も入っています。客先へ渡すのは「新旧見積書」だけにしてください。",
                        "Excelに出力", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    MessageBox.Show(this, "書き出せませんでした（ファイルを開いていないか確かめてください）。\r\n" + ex.Message, "Excelに出力", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void Print()
        {
            var printer = new CostEstimatePrinter(_oldPanel.Estimate.Clone(), _newPanel.Estimate.Clone());
            try
            {
                using (var doc = printer.CreateDocument())
                using (var preview = new PrintPreviewDialog { Document = doc, Width = 1000, Height = 800, UseAntiAlias = true })
                {
                    preview.ShowDialog(this);
                }
            }
            catch (InvalidPrinterException ex)
            {
                MessageBox.Show(this, "プリンターが見つからないため、印刷できません。\r\n" + ex.Message, "印刷", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
