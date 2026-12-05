using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    internal sealed class ClassificationRulesForm : Form
    {
        private readonly AppServices _services;
        private readonly DataGridView _grid = new DataGridView { Dock = DockStyle.Fill, AutoGenerateColumns = false, ReadOnly = true,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, RowHeadersVisible = false };
        private readonly TextBox _name = new TextBox { Width = 240, MaxLength = 100 };
        private readonly TextBox _words = new TextBox { Width = 300, MaxLength = 1000 };
        private readonly TextBox _extension = new TextBox { Width = 90, MaxLength = 11 };
        private readonly TextBox _reason = new TextBox { Width = 420, MaxLength = 1000 };
        private readonly ComboBox _project = new ComboBox { Width = 280, DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = "Name" };
        private readonly ComboBox _category = new ComboBox { Width = 160, DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly CheckBox _automatic = new CheckBox { Text = "新規ファイル取込時に自動適用", AutoSize = true };
        private readonly CheckBox _enabled = new CheckBox { Text = "有効", AutoSize = true, Checked = true };
        private readonly Label _status = new Label { Dock = DockStyle.Fill };
        private string _id = "", _sourceReceipt = "";
        private long _revision;
        private string StoreRoot => Path.Combine(_services.WorkspaceRoot, "_案件デスク資料");
        private LocalDocumentStore Store()
        {
            if (!Directory.Exists(_services.WorkspaceRoot)) throw new DirectoryNotFoundException("設定された保存ルートがありません。");
            return new LocalDocumentStore(StoreRoot);
        }
        public ClassificationRulesForm(AppServices services, DocumentReceipt? source = null, Guid? initialProject = null, string category = "その他")
        {
            _services = services; UiStyle.Apply(this); Text = "資料の分類ルール"; ClientSize = new Size(1100, 760);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 5, ColumnCount = 1, Padding = new Padding(16) };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 80)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 180));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 55)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            layout.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "元のファイル名を、空白区切りの全検索語と拡張子で照合する。検索語は文字列そのものとして扱う。本文・保存元フォルダは対象外。\r\n初期は候補提示のみ。自動を選んでも、複数の分類先への一致・完了案件・手動分類/解除履歴がある資料は自動適用しない。\r\nOutlookの会話追跡には適用しない。原本の名前・場所は変更せず、営業案件との関連を記録する。" }, 0, 0);
            var editor = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true };
            Add(editor, "規則名", _name); Add(editor, "検索語（AND）", _words); Add(editor, "拡張子", _extension); editor.SetFlowBreak(_extension, true);
            Add(editor, "営業案件", _project); Add(editor, "分類", _category); editor.Controls.Add(_enabled); editor.Controls.Add(_automatic); editor.SetFlowBreak(_automatic, true);
            Add(editor, "変更理由", _reason); layout.Controls.Add(editor, 0, 1);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill };
            actions.Controls.Add(Button("新規", New, 100)); actions.Controls.Add(Button("確認して保存", Save, 180));
            actions.Controls.Add(Button("選択規則を編集", Edit, 190)); actions.Controls.Add(Button("停止 / 再開", Toggle, 150));
            actions.Controls.Add(Button("履歴を見る", History, 160)); actions.Controls.Add(Button("読み直す", Reload, 130)); layout.Controls.Add(actions, 0, 2);
            foreach (var pair in new[] { new[] { "Name", "規則名" }, new[] { "Condition", "条件" }, new[] { "Target", "分類先" }, new[] { "Mode", "動作" }, new[] { "Revision", "版" } })
                _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = pair[0], HeaderText = pair[1], AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            layout.Controls.Add(_grid, 0, 3); layout.Controls.Add(_status, 0, 4); Controls.Add(layout);
            _category.Items.AddRange(LocalDocumentStore.Categories.Cast<object>().ToArray()); _category.SelectedItem = category;
            _project.DataSource = services.Db.ListSalesProjects().ToList(); if (initialProject.HasValue) _project.SelectedItem = services.Db.GetSalesProject(initialProject.Value) is SalesProject p ? _project.Items.Cast<SalesProject>().FirstOrDefault(q => q.Id == p.Id) : null;
            if (source != null)
            {
                _sourceReceipt = source.Id; var stem = Path.GetFileNameWithoutExtension(source.OriginalName);
                _name.Text = "分類 " + stem.Substring(0, Math.Min(stem.Length, 80)); _words.Text = stem;
                _extension.Text = Path.GetExtension(source.OriginalName); _reason.Text = "資料を確認して分類規則を作成";
            }
            Run(Reload);
        }
        private static void Add(FlowLayoutPanel panel, string label, Control control)
        { panel.Controls.Add(new Label { Text = label, AutoSize = true }); panel.Controls.Add(control); }
        private void New() { _id = ""; _revision = 0; _sourceReceipt = ""; _name.Clear(); _words.Clear(); _extension.Clear(); _reason.Clear(); _automatic.Checked = false; _enabled.Checked = true; }
        private void Reload()
        {
            var names = _services.Db.ListSalesProjects().ToDictionary(p => p.Id.ToString("N"), p => p.Name + (p.IsClosed ? "（完了）" : ""));
            _grid.DataSource = Store().ListClassificationRules().Select(r => new RuleRow(r, names.TryGetValue(r.ProjectId, out var name) ? name : "案件情報なし")).ToList();
            _status.Text = "編集中: " + (_id.Length == 0 ? "新規" : _name.Text + " / 版 " + _revision) + (_sourceReceipt.Length == 0 ? "" : " / 元資料の受領IDを記録する");
        }
        private RuleRow Selected() => _grid.CurrentRow?.DataBoundItem as RuleRow ?? throw new InvalidOperationException("分類規則を選んでください。");
        private void Edit()
        {
            var r = Selected().Rule; _id = r.Id; _revision = r.Revision; _sourceReceipt = r.SourceReceiptId;
            _name.Text = r.Name; _words.Text = r.Words; _extension.Text = r.Extension; _category.SelectedItem = r.Category; _enabled.Checked = r.Enabled; _automatic.Checked = r.Automatic;
            _project.SelectedItem = _project.Items.Cast<SalesProject>().FirstOrDefault(p => p.Id.ToString("N") == r.ProjectId); _reason.Clear(); _status.Text = "選択規則を編集中 / 版 " + r.Revision;
        }
        private void Save()
        {
            var project = _project.SelectedItem as SalesProject ?? throw new InvalidOperationException("営業案件を選んでください。");
            if (_enabled.Checked && (_services.Db.GetSalesProject(project.Id)?.IsClosed ?? true)) throw new InvalidOperationException("分類先が完了、または存在しません。");
            var category = _category.SelectedItem as string ?? throw new InvalidOperationException("分類を選んでください。");
            if (string.IsNullOrWhiteSpace(_name.Text) || string.IsNullOrWhiteSpace(_words.Text) || string.IsNullOrWhiteSpace(_reason.Text))
                throw new ArgumentException("規則名・検索語・変更理由を入力してください。");
            if (MessageBox.Show(this, "「" + _words.Text + "」と拡張子「" + _extension.Text + "」に一致した資料を\r\n「" + project.Name + " / " + category + "」の"
                + (_automatic.Checked ? "自動分類対象" : "分類候補") + "にします。\r\n検索語と対象を確認して保存しますか？", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            var saved = Store().SaveClassificationRule(new ClassificationRule { Id = _id, Name = _name.Text, Words = _words.Text, Extension = _extension.Text,
                ProjectId = project.Id.ToString("N"), Category = category, Enabled = _enabled.Checked, Automatic = _automatic.Checked,
                Reason = _reason.Text, SourceReceiptId = _sourceReceipt }, _revision, DateTimeOffset.Now);
            _id = saved.Id; _revision = saved.Revision; Reload();
        }
        private void Toggle()
        {
            var r = Selected().Rule;
            if (!r.Enabled && (_services.Db.GetSalesProject(Guid.Parse(r.ProjectId))?.IsClosed ?? true)) throw new InvalidOperationException("分類先が完了、または存在しません。");
            if (MessageBox.Show(this, "「" + r.Name + "」を" + (r.Enabled ? "停止" : "再開") + "しますか？", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            Store().SaveClassificationRule(new ClassificationRule { Id = r.Id, Name = r.Name, ProjectId = r.ProjectId, Category = r.Category,
                Words = r.Words, Extension = r.Extension, Enabled = !r.Enabled, Automatic = r.Automatic, SourceReceiptId = r.SourceReceiptId,
                Reason = r.Enabled ? "本人操作による停止" : "本人操作による再開" }, r.Revision, DateTimeOffset.Now); Reload();
        }
        private void History()
        {
            var selected = Selected().Rule;
            var projects = _services.Db.ListSalesProjects().ToDictionary(p => p.Id.ToString("N"), p => p.Name);
            var receipts = Store().ListReceipts().ToDictionary(r => r.Id, r => r.OriginalName);
            var text = string.Join("\r\n\r\n", Store().ListClassificationRules(true).Where(r => r.Id == selected.Id).OrderByDescending(r => r.Revision).Take(50).Select(r =>
                r.RecordedAt + " 版" + r.Revision + " " + (r.Enabled ? "有効" : "停止") + " / " + (r.Automatic ? "自動" : "候補")
                + "\r\n条件: " + r.Words + " / " + r.Extension + "\r\n分類先: " + (projects.TryGetValue(r.ProjectId, out var name) ? name : "案件情報なし") + " / " + r.Category + "\r\n理由: " + r.Reason + "\r\n元資料: " + (receipts.TryGetValue(r.SourceReceiptId, out var original) ? original : "指定なし/記録なし")));
            MessageBox.Show(this, text, "分類規則の変更履歴（最新50版）");
        }
        private Button Button(string text, Action action, int width)
        { var b = UiStyle.CreateButton(text, false, width); b.Click += (s, e) => Run(action); return b; }
        private void Run(Action action)
        { try { action(); } catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException || ex is SerializationException || ex is FormatException || ex is Microsoft.Data.Sqlite.SqliteException) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); } }
        private sealed class RuleRow
        {
            public ClassificationRule Rule { get; }
            public string Name => Rule.Name;
            public string Condition => Rule.Words + (Rule.Extension.Length == 0 ? "（拡張子指定なし）" : " / " + Rule.Extension);
            public string Target { get; }
            public string Mode => (Rule.Enabled ? "有効" : "停止") + " / " + (Rule.Automatic ? "新規取込時に自動" : "候補のみ");
            public long Revision => Rule.Revision;
            public RuleRow(ClassificationRule rule, string project) { Rule = rule; Target = project + " / " + rule.Category; }
        }
    }
}
