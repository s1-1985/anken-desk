using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    internal sealed class ProjectMemoryForm : Form, IProjectScopedView
    {
        private readonly AppServices _services;
        private readonly ComboBox _project = new ComboBox { Width = 270, DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = "Name" };
        private readonly TextBox _search = new TextBox { Width = 180 };
        private readonly TextBox _title = new TextBox { Dock = DockStyle.Fill, MaxLength = 200 };
        private readonly TextBox _content = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, MaxLength = 8000 };
        private readonly TextBox _evidence = new TextBox { Width = 320, MaxLength = 2000 };
        private readonly TextBox _reason = new TextBox { Width = 300, MaxLength = 1000 };
        private readonly ComboBox _kind = new ComboBox { Width = 130, DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ComboBox _state = new ComboBox { Width = 100, DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly DateTimePicker _occurred = new DateTimePicker { Width = 130, Format = DateTimePickerFormat.Short };
        private readonly DateTimePicker _valid = new DateTimePicker { Width = 145, Format = DateTimePickerFormat.Short, ShowCheckBox = true, Checked = false };
        private readonly CheckedListBox _sources = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, HorizontalScrollbar = true, DisplayMember = "Label" };
        private readonly ComboBox _conflict = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = "Label", DropDownWidth = 600 };
        private readonly TextBox _status = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Multiline = true };
        private readonly DataGridView _grid = new DataGridView { Dock = DockStyle.Fill, AutoGenerateColumns = false, ReadOnly = true,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, RowHeadersVisible = false };
        private List<ProjectMemoryEntry> _entries = new List<ProjectMemoryEntry>();
        private string _id = Guid.NewGuid().ToString("N");
        private long _revision;
        private Guid? _loadedProject, _editingProject;
        private string _loadedWorkspace = "";
        private bool _loading, _dirty;
        private LocalDocumentStore Store(string? workspace = null)
        {
            if (workspace == null)
            {
                if (_loadedProject != Project().Id || !string.Equals(_loadedWorkspace, _services.WorkspaceRoot, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("案件または保存先が変わっています。読み直してください。");
                workspace = _loadedWorkspace;
            }
            if (!Directory.Exists(workspace)) throw new DirectoryNotFoundException("設定された保存ルートがありません。");
            return new LocalDocumentStore(Path.Combine(workspace, "_案件デスク資料"));
        }
        public ProjectMemoryForm(AppServices services, Guid? initialProject = null)
        {
            _services = services; UiStyle.Apply(this); Text = "案件記憶・判断履歴"; ClientSize = new Size(1120, 820);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 6, ColumnCount = 1, Padding = new Padding(16) };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 65)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 38)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 62));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 95)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 65));
            layout.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "事実・希望・合意・推測・判断を区別して記録する。変更は理由付きで履歴を残す。期限切れは表示で区別する。本文8000字まで。\r\n根拠資料は案件に関連付けたものから選ぶ。口頭確認等は根拠メモへ記入する。保存は本人の確認後。AI通信なし。" }, 0, 0);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true };
            actions.Controls.Add(_project); actions.Controls.Add(Button("新規", () => { if (Discard()) { Reload(); LoadEntry(null); } }, 90));
            actions.Controls.Add(Button("選択記録を編集", () => { if (Discard()) LoadEntry(Selected()); }, 180));
            actions.Controls.Add(Button("変更履歴", History, 130)); actions.Controls.Add(new Label { Text = "検索", AutoSize = true }); actions.Controls.Add(_search);
            layout.Controls.Add(actions, 0, 1);
            foreach (var pair in new[] { new[] { "Title", "件名" }, new[] { "Kind", "種別" }, new[] { "State", "状態・期限" }, new[] { "Date", "発生日" }, new[] { "Revision", "版" } })
                _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = pair[0], HeaderText = pair[1], AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            layout.Controls.Add(_grid, 0, 2);
            var editor = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4 };
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65)); editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 32)); editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
            editor.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 82));
            editor.Controls.Add(_title, 0, 0); editor.Controls.Add(new Label { Text = "根拠資料（複数可）", AutoSize = true }, 1, 0);
            var attributes = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true }; attributes.Controls.Add(_kind); attributes.Controls.Add(_state);
            attributes.Controls.Add(new Label { Text = "発生日", AutoSize = true }); attributes.Controls.Add(_occurred);
            attributes.Controls.Add(new Label { Text = "期限", AutoSize = true }); attributes.Controls.Add(_valid); editor.Controls.Add(attributes, 0, 1);
            editor.Controls.Add(_content, 0, 2); editor.Controls.Add(_sources, 1, 1); editor.SetRowSpan(_sources, 2);
            var notes = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true };
            notes.Controls.Add(new Label { Text = "根拠メモ", AutoSize = true }); notes.Controls.Add(_evidence); notes.SetFlowBreak(_evidence, true);
            notes.Controls.Add(new Label { Text = "変更理由", AutoSize = true }); notes.Controls.Add(_reason); editor.Controls.Add(notes, 0, 3);
            var related = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
            related.RowStyles.Add(new RowStyle(SizeType.Absolute, 26)); related.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            related.Controls.Add(new Label { Text = "矛盾候補（本人が指定）", AutoSize = true }, 0, 0); related.Controls.Add(_conflict, 0, 1); editor.Controls.Add(related, 1, 3);
            layout.Controls.Add(editor, 0, 3);
            var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true }; footer.Controls.Add(Button("確認して保存", Save, 180));
            footer.Controls.Add(Button("ファイルを根拠に追加", AttachEvidenceFile, 190));
            footer.Controls.Add(Button("根拠の保存場所", OpenSource, 190)); footer.Controls.Add(Button("MDを再生成", RefreshViews, 160));
            footer.Controls.Add(Button("元の相談・判断を確認", OpenDecisionEvidence, 200));
            footer.Controls.Add(Button("保存済み根拠資料を確認", OpenDocumentEvidence, 210));
            footer.Controls.Add(Button("案件フォルダ", OpenDirectory, 180)); footer.Controls.Add(Button("保存済み記憶でAI相談", Consult, 190)); footer.Controls.Add(Button("読み直す", () => { if (Discard()) { Reload(); LoadEntry(null); } }, 130)); layout.Controls.Add(footer, 0, 4); layout.Controls.Add(_status, 0, 5); Controls.Add(layout);
            _loading = true; _kind.Items.AddRange(LocalDocumentStore.MemoryKinds.Cast<object>().ToArray()); _state.Items.AddRange(LocalDocumentStore.MemoryStates.Cast<object>().ToArray());
            _project.DataSource = _services.Db.ListSalesProjects().ToList(); if (initialProject.HasValue) _project.SelectedItem = _project.Items.Cast<SalesProject>().FirstOrDefault(p => p.Id == initialProject.Value); _loading = false;
            foreach (var box in new[] { _title, _content, _evidence, _reason }) box.TextChanged += (s, e) => { if (!_loading) _dirty = true; };
            _kind.SelectedIndexChanged += (s, e) => { if (!_loading) _dirty = true; }; _state.SelectedIndexChanged += (s, e) => { if (!_loading) _dirty = true; };
            _conflict.SelectedIndexChanged += (s, e) => { if (!_loading) _dirty = true; }; _sources.ItemCheck += (s, e) => { if (!_loading) _dirty = true; };
            _occurred.ValueChanged += (s, e) => { if (!_loading) _dirty = true; }; _valid.ValueChanged += (s, e) => { if (!_loading) _dirty = true; };
            _search.TextChanged += (s, e) => Display();
            _project.SelectionChangeCommitted += (s, e) => Run(() =>
            { if (!Discard()) { _project.SelectedItem = _project.Items.Cast<SalesProject>().FirstOrDefault(p => p.Id == _loadedProject); return; } Reload(); LoadEntry(null); });
            FormClosing += (s, e) => { if (!Discard()) e.Cancel = true; };
            Run(() => { Reload(); LoadEntry(null); });
        }
        void IProjectScopedView.LockProject() { _project.Enabled = false; _project.Visible = false; } // 案件は案件画面の上の欄で選ぶ

        bool IProjectScopedView.ConfirmLeave() => Discard();

        void IProjectScopedView.RefreshView()
        {
            // 編集中の記憶を消さないよう、自動では読み直さない（「読み直す」で更新する）
        }

        private SalesProject Project() => _project.SelectedItem as SalesProject ?? throw new InvalidOperationException("営業案件を選んでください。");
        private void Reload()
        {
            var p = Project(); _editingProject = null; _loadedProject = null; _loadedWorkspace = "";
            var workspace = _services.WorkspaceRoot;
            try { var entries = Store(workspace).ListProjectMemory(p.Id, true).ToList(); _entries = entries; _loadedProject = p.Id; _loadedWorkspace = workspace; Display(); }
            catch { _entries.Clear(); _grid.DataSource = null; _loadedProject = null; _loadedWorkspace = ""; throw; }
        }
        private void Display()
        {
            var words = _search.Text.Split(new[] { ' ', '　' }, StringSplitOptions.RemoveEmptyEntries);
            _grid.DataSource = _entries.GroupBy(e => e.Id).Select(g => g.Last()).Where(e => words.All(w => (e.Title + " " + e.Content + " " + e.EvidenceNote + " " + e.Reason + " " + e.Kind + " " + e.State + " " + e.OccurredOn).IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderByDescending(e => e.OccurredOn, StringComparer.Ordinal).Select(e => new MemoryRow(e)).ToList();
        }
        private ProjectMemoryEntry Selected() => (_grid.CurrentRow?.DataBoundItem as MemoryRow)?.Entry ?? throw new InvalidOperationException("記憶を選んでください。");
        private bool Discard() => !_dirty || MessageBox.Show(this, "編集中の内容を破棄して移動しますか？", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        private void LoadEntry(ProjectMemoryEntry? entry)
        {
            var project = Project(); _editingProject = null; _loading = true;
            try
            {
                _id = entry?.Id ?? Guid.NewGuid().ToString("N"); _revision = entry?.Revision ?? 0;
                _title.Text = entry?.Title ?? ""; _content.Text = entry?.Content ?? ""; _evidence.Text = entry?.EvidenceNote ?? ""; _reason.Clear();
                _kind.SelectedItem = entry?.Kind ?? "事実"; _state.SelectedItem = entry?.State ?? "未確認";
                _kind.Enabled = entry?.DecisionSource == null;
                _occurred.Value = entry == null ? DateTime.Today : DateTime.ParseExact(entry.OccurredOn, "yyyyMMdd", CultureInfo.InvariantCulture);
                _valid.Checked = entry != null && entry.ValidUntil.Length > 0; _valid.Value = _valid.Checked ? DateTime.ParseExact(entry!.ValidUntil, "yyyyMMdd", CultureInfo.InvariantCulture) : DateTime.Today;
                var store = Store(); var ids = store.ListAssignments().Where(a => a.ProjectId == project.Id.ToString("N")).Select(a => a.ReceiptId).Concat(entry?.SourceReceiptIds ?? new List<string>()).ToHashSet();
                _sources.Items.Clear(); foreach (var receipt in store.ListReceipts().Where(r => ids.Contains(r.Id))) _sources.Items.Add(new SourceRow(receipt), entry?.SourceReceiptIds.Contains(receipt.Id) ?? false);
                var choices = new List<ConflictChoice> { new ConflictChoice(null) }; choices.AddRange(_entries.GroupBy(e => e.Id).Select(g => g.Last()).Where(e => e.Id != _id).Select(e => new ConflictChoice(e)));
                if (entry != null && entry.ConflictingItemId.Length > 0 && !choices.Any(c => c.Entry?.Id == entry.ConflictingItemId && c.Entry.Revision == entry.ConflictingRevision))
                    choices.Add(new ConflictChoice(_entries.Single(e => e.Id == entry.ConflictingItemId && e.Revision == entry.ConflictingRevision)));
                _conflict.DataSource = choices; _conflict.SelectedItem = choices.FirstOrDefault(c => c.Entry?.Id == entry?.ConflictingItemId && c.Entry?.Revision == entry?.ConflictingRevision) ?? choices[0];
                _status.Text = "編集中: " + (_revision == 0 ? "新規（未確認）" : "版 " + _revision) + "。保存時に変更理由と状態・根拠を確認する。"
                    + (entry?.DecisionSource == null ? "" : "\r\n相談判断由来（確定への変更不可）: " + entry.DecisionSource.RequestId + " / 判断版 " + entry.DecisionSource.Revision);
                _dirty = false; _editingProject = project.Id;
            }
            finally { _loading = false; }
        }
        private void Save()
        {
            if (_editingProject != Project().Id || _loadedProject != Project().Id) throw new InvalidOperationException("案件の記憶を読み直してから保存してください。");
            var project = _services.Db.GetSalesProject(Project().Id) ?? throw new InvalidOperationException("営業案件がありません。");
            var conflict = (_conflict.SelectedItem as ConflictChoice)?.Entry;
            var input = new ProjectMemoryEntry { Id = _id, ProjectId = project.Id.ToString("N"), Title = _title.Text, Content = _content.Text, Kind = (string)_kind.SelectedItem,
                State = (string)_state.SelectedItem, EvidenceNote = _evidence.Text, Reason = _reason.Text, OccurredOn = _occurred.Value.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
                ValidUntil = _valid.Checked ? _valid.Value.ToString("yyyyMMdd", CultureInfo.InvariantCulture) : "", SourceReceiptIds = _sources.CheckedItems.Cast<SourceRow>().Select(r => r.Receipt.Id).ToList(),
                ConflictingItemId = conflict?.Id ?? "", ConflictingRevision = conflict?.Revision ?? 0 };
            if (string.IsNullOrWhiteSpace(input.Title) || string.IsNullOrWhiteSpace(input.Content) || string.IsNullOrWhiteSpace(input.Reason))
                throw new ArgumentException("件名・本文・変更理由を入力してください。");
            if (MessageBox.Show(this, "「" + input.Title + "」を「" + input.Kind + " / " + input.State + "」として保存します。\r\n根拠資料 " + input.SourceReceiptIds.Count + "件。有効期限 "
                + (input.ValidUntil.Length == 0 ? "未指定" : input.ValidUntil) + "。\r\n事実・希望・推測の区別、本文と変更理由を確認しましたか？", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            var store = Store(); var revision = _revision;
            var result = Background.Run(this, "記憶と変更履歴を保存しています。", () => store.SaveProjectMemory(project, input, revision, true, DateTimeOffset.Now));
            _id = result.Entry.Id; _revision = result.Entry.Revision; _dirty = false; _status.Text = "記憶の履歴は保存済み。表示を読み直しています。"; Reload(); LoadEntry(result.Entry); _status.Text = result.ViewError.Length == 0 ? "記憶とMDを保存した。" : result.ViewError;
        }
        private void History()
        {
            var selected = Selected(); var lines = _entries.Where(e => e.Id == selected.Id).OrderByDescending(e => e.Revision).Take(50).Select(e =>
                e.RecordedAt + " / 版 " + e.Revision + " / " + e.Kind + " / " + e.State + "\r\n" + e.Title + "\r\n" + e.Content + "\r\n根拠メモ: " + e.EvidenceNote + "\r\n変更理由: " + e.Reason);
            using (var dialog = new Form { Text = "記憶の変更履歴（最新50版）", ClientSize = new Size(850, 650) })
            { UiStyle.Apply(dialog); dialog.Controls.Add(new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Text = string.Join("\r\n\r\n", lines) }); dialog.ShowDialog(this); }
        }
        private void AttachEvidenceFile()
        {
            var project = Project();
            if (_editingProject != project.Id) throw new InvalidOperationException("案件の記憶を読み直してください。");
            if (_sources.CheckedItems.Count >= 20) throw new InvalidOperationException("根拠資料は20件までです。先に選択を減らしてください。");
            var store = Store();
            using (var file = new OpenFileDialog { Title = "根拠に使うファイルを選択", RestoreDirectory = true })
            {
                if (file.ShowDialog(this) != DialogResult.OK) return;
                var path = file.FileName;
                using (var dialog = new Form { Text = "根拠資料の取込確認", ClientSize = new Size(540, 260) })
                {
                    UiStyle.Apply(dialog);
                    var summary = new TextBox { Left = 16, Top = 12, Width = 508, Height = 110,
                        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                        Text = "案件: " + project.Name + "\r\n資料: " + path
                            + "\r\n保管庫にコピーし、この案件に関連付けます。資料日は取込日（暫定）です。記憶の編集を取り消しても資料と関連は残ります。" };
                    var category = new ComboBox { Left = 100, Top = 136, Width = 220, DropDownStyle = ComboBoxStyle.DropDownList };
                    category.Items.AddRange(LocalDocumentStore.Categories.Cast<object>().ToArray());
                    category.SelectedItem = "その他";
                    var confirm = UiStyle.CreateButton("取り込んで選択", true, 180);
                    confirm.Location = new Point(16, 186);
                    var cancel = UiStyle.CreateButton("キャンセル", false, 140);
                    cancel.Location = new Point(212, 186);
                    cancel.DialogResult = DialogResult.Cancel;
                    dialog.CancelButton = cancel;
                    dialog.Controls.AddRange(new Control[] { summary, new Label { Left = 16, Top = 140, Text = "分類", AutoSize = true }, category, confirm, cancel });
                    var eventId = Guid.NewGuid();
                    var receivedAt = DateTimeOffset.Now;
                    confirm.Click += (sender, args) => Run(() =>
                    {
                        if (!string.Equals(_loadedWorkspace, _services.WorkspaceRoot, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException("保存先が変更されています。記憶を読み直してください。");
                        var selectedCategory = (string)category.SelectedItem;
                        category.Enabled = false;
                        confirm.Text = "同じ受領で再試行";
                        var receipt = Background.Run(dialog, "資料を保管し、案件に関連付けています。", () =>
                        {
                            var saved = store.Receive(path, eventId, receivedAt);
                            store.AssignInitially(saved.Id, project, selectedCategory, "記憶の根拠資料として本人が指定", receivedAt);
                            if (!store.ListAssignments().Any(a => a.ReceiptId == saved.Id && a.ProjectId == project.Id.ToString("N")))
                                throw new InvalidOperationException("案件との関連が解除されています。資料一覧で確認してください。");
                            return saved;
                        });
                        _sources.SelectedIndex = _sources.Items.Add(new SourceRow(receipt), true);
                        _dirty = true;
                        _status.Text = "資料を案件に登録し、編集欄の根拠に選択した。記憶に反映するには「確認して保存」を押してください。";
                        dialog.DialogResult = DialogResult.OK;
                    });
                    dialog.ShowDialog(this);
                }
            }
        }
        private void OpenDocumentEvidence()
        {
            var selected = Selected(); var project = Project(); var store = Store(); var workspace = _loadedWorkspace;
            var evidence = Background.Run(this, "保存済み記憶の根拠資料を確認しています。", () =>
                store.ResolveMemoryDocumentEvidence(project.Id, selected.Id, selected.Revision));
            if (_dirty) _status.Text = "編集途中の内容は含めず、一覧で選んだ保存済み記憶の根拠資料を表示する。";
            using (var dialog = new MemoryDocumentEvidenceForm(evidence, project.Name, _services.Db, source =>
            {
                if (!string.Equals(workspace, _services.WorkspaceRoot, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("保存先が変更されています。記憶を読み直してください。");
                return store.ResolveMemoryDocumentOriginalPath(project.Id, selected.Id, selected.Revision, source.ReceiptId, source.Hash);
            })) dialog.ShowDialog(this);
        }
        private void OpenDecisionEvidence()
        {
            var selected = Selected(); var project = Project(); var store = Store();
            var evidence = Background.Run(this, "保存済み記憶の出典と根拠を確認しています。", () =>
                store.ResolveMemoryDecisionEvidence(project.Id, selected.Id, selected.Revision));
            if (_dirty) _status.Text = "編集途中の内容は含めず、一覧で選んだ保存済み記憶の出典を表示する。";
            using (var dialog = new MemoryDecisionEvidenceForm(evidence, project.Name)) dialog.ShowDialog(this);
        }
        private void Consult()
        {
            if (_dirty) _status.Text = "保存前の編集は含めず、一覧の選択記憶の保存済み最新版を参考情報にする。";
            var selected = Selected(); var project = Project(); var store = Store();
            var context = Background.Run(this, "選択した記憶の最新版を確認しています。", () => store.ProjectMemoryConsultationContext(project.Id, selected.Id, DateTimeOffset.Now));
            using (var dialog = new ManualAiForm(_services.Db, context)) dialog.ShowDialog(this);
        }
        private void RefreshViews() { var project = Project(); var store = Store(); Background.Run(this, "記憶MDを再生成しています。", () => { store.RefreshProjectMemory(project.Id, DateTimeOffset.Now); return true; }); _status.Text = "記憶MDを再生成した。本人が編集したMDは無断上書きしない。"; }
        private void OpenSource() { var receipt = (_sources.SelectedItem as SourceRow)?.Receipt ?? throw new InvalidOperationException("根拠資料を選んでください。"); var path = Store().OriginalPath(receipt.Id); Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true }); }
        private void OpenDirectory() { var path = Store().EnsureProjectDirectory(Project()); Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        private Button Button(string text, Action action, int width) { var b = UiStyle.CreateButton(text, false, width); b.Click += (s, e) => Run(action); return b; }
        private void Run(Action action) { try { action(); } catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException || ex is SerializationException || ex is FormatException || ex is Microsoft.Data.Sqlite.SqliteException || ex is System.ComponentModel.Win32Exception) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); } }
        private sealed class SourceRow { public DocumentReceipt Receipt { get; } public string Label => Receipt.DateDisplay + " " + Receipt.OriginalName; public SourceRow(DocumentReceipt receipt) { Receipt = receipt; } }
        private sealed class ConflictChoice { public ProjectMemoryEntry? Entry { get; } public string Label => Entry == null ? "指定なし" : Entry.Title + " / 版 " + Entry.Revision; public ConflictChoice(ProjectMemoryEntry? entry) { Entry = entry; } }
        private sealed class MemoryRow { public ProjectMemoryEntry Entry { get; } public string Title => Entry.Title; public string Kind => Entry.Kind; public string State => Entry.EffectiveState(DateTimeOffset.Now); public string Date => Entry.OccurredOn; public long Revision => Entry.Revision; public MemoryRow(ProjectMemoryEntry entry) { Entry = entry; } }
    }
}
