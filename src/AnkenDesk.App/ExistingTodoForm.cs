using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    internal sealed class ExistingTodoForm : Form, IProjectScopedView
    {
        private readonly AppServices _services;
        private readonly TextBox _url = new TextBox { Width = 470, MaxLength = 2048 };
        private readonly ComboBox _project = new ComboBox { Width = 320, DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = "Label" };
        private readonly TextBox _title = new TextBox { Dock = DockStyle.Fill, MaxLength = 250 };
        private readonly TextBox _notes = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, MaxLength = 4000 };
        private readonly DateTimePicker _date = new DateTimePicker { Width = 150, Format = DateTimePickerFormat.Short };
        private readonly TextBox _preview = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
        private readonly CheckBox _approved = new CheckBox { Text = "ToDoへ渡せる内容と転記先・全文を確認した", AutoSize = true };
        private readonly TextBox _status = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true };
        private readonly List<Button> _copies = new List<Button>();
        private TodoTransferDraft? _draft;
        private ProjectChoice? _previousChoice;
        private bool _memoCopied;

        public ExistingTodoForm(AppServices services, Guid? initialProject = null)
        {
            _services = services; UiStyle.Apply(this); Text = "既存ToDoとの連携"; ClientSize = new Size(1120, 800);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7, Padding = new Padding(16) };
            foreach (var height in new[] { 95, 65, 50 }) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 55)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 75));
            layout.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "スマホと同じ既存ToDoを通常ブラウザで開く。リスト／カレンダーや操作は、そのまま使う。\r\n初回は、普段使っているToDoのURLを登録してください。転記用の文面は右側で確認してからコピーする。\r\n日付はToDoのカレンダーで選び、追加・変更・重要・ラベルはToDo画面で保存する。この画面では登録・同期済みとは判定しない。" }, 0, 0);
            var connection = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true };
            connection.Controls.Add(new Label { Text = "ToDoのURL", AutoSize = true }); connection.Controls.Add(_url);
            connection.Controls.Add(Button("URLを保存", SaveUrl, 150)); connection.Controls.Add(Button("既存ToDoを開く", OpenTodo, 200)); layout.Controls.Add(connection, 0, 1);
            var target = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true };
            target.Controls.Add(new Label { Text = "関連案件（任意）", AutoSize = true }); target.Controls.Add(_project);
            target.Controls.Add(new Label { Text = "タスクの日付", AutoSize = true }); target.Controls.Add(_date);
            target.Controls.Add(Button("転記内容を確認", Prepare, 190)); layout.Controls.Add(target, 0, 2);
            var editors = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
            editors.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45)); editors.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
            editors.RowStyles.Add(new RowStyle(SizeType.Absolute, 35)); editors.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var titlePanel = new Panel { Dock = DockStyle.Fill }; titlePanel.Controls.Add(_title); titlePanel.Controls.Add(new Label { Text = "タスク名", Dock = DockStyle.Left, Width = 85 });
            editors.Controls.Add(titlePanel, 0, 0); editors.Controls.Add(new Label { Text = "転記先とコピー対象の全文（まだToDoへは登録していない）", AutoSize = true }, 1, 0);
            var notePanel = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
            notePanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 28)); notePanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            notePanel.Controls.Add(new Label { Text = "メモ（4000字まで）", AutoSize = true }, 0, 0); notePanel.Controls.Add(_notes, 0, 1);
            editors.Controls.Add(notePanel, 0, 1); editors.Controls.Add(_preview, 1, 1); layout.Controls.Add(editors, 0, 3);
            layout.Controls.Add(_approved, 0, 4);
            var copies = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true };
            foreach (var pair in new[] { new[] { "title", "タスク名をコピー" }, new[] { "memo", "メモをコピー" }, new[] { "key", "案件の検索キーをコピー" } })
            {
                var field = pair[0]; var button = Button(pair[1], () => Copy(field), field == "key" ? 250 : 170); button.Tag = field; _copies.Add(button); copies.Controls.Add(button);
            }
            layout.Controls.Add(copies, 0, 5); layout.Controls.Add(_status, 0, 6); Controls.Add(layout);
            var projects = new List<ProjectChoice> { new ProjectChoice(null) }; projects.AddRange(services.Db.ListSalesProjects().Select(p => new ProjectChoice(p)));
            _project.DataSource = projects; if (initialProject.HasValue) _project.SelectedItem = projects.FirstOrDefault(p => p.Project?.Id == initialProject.Value) ?? projects[0];
            _url.Text = services.ExistingTodoUrl; SeedTitle(); _previousChoice = _project.SelectedItem as ProjectChoice;
            _project.SelectionChangeCommitted += (s, e) =>
            {
                if (HasUserText(_previousChoice?.Project) && MessageBox.Show(this, "案件を切り替えると、転記用の件名・メモを初期化します。続けますか？", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                { _project.SelectedItem = _previousChoice; return; }
                _previousChoice = _project.SelectedItem as ProjectChoice; _notes.Clear(); SeedTitle(); InvalidateDraft();
            };
            _title.TextChanged += (s, e) => InvalidateDraft(); _notes.TextChanged += (s, e) => InvalidateDraft();
            _url.TextChanged += (s, e) => InvalidateDraft(); _date.ValueChanged += (s, e) => InvalidateDraft();
            _approved.CheckedChanged += (s, e) => EnableCopies(); EnableCopies();
            FormClosing += (s, e) =>
            {
                if (!_memoCopied && HasUserText(Project()) && MessageBox.Show(this, "転記用の文面はこの画面には保存されません。閉じますか？", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) e.Cancel = true;
            };
            _status.Text = "案件の検索キーはToDoのメモへ貼り付ける。ToDoの検索欄でそのキーを検索すると同じ案件のタスクを探せる。\r\n見つからないときは、ToDo側のラベル絞り込み・完了表示も確認してください。";
        }
        void IProjectScopedView.LockProject() => _project.Enabled = false;

        bool IProjectScopedView.ConfirmLeave() => _memoCopied || !HasUserText(Project()) || MessageBox.Show(this, "転記用の文面はこの画面には保存されません。破棄して進みますか？", Text,
            MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

        void IProjectScopedView.RefreshView()
        {
            // 入力中の転記文を消さないよう、自動では読み直さない
        }

        private static string SuggestedTitle(SalesProject? project) => project == null ? "" : project.Name + " / 対応";
        private bool HasUserText(SalesProject? project) => _notes.Text.Length > 0 || (_title.Text.Length > 0 && _title.Text != SuggestedTitle(project));
        private SalesProject? Project() => (_project.SelectedItem as ProjectChoice)?.Project;
        private void SeedTitle() { _title.Text = SuggestedTitle(Project()); }
        private void InvalidateDraft() { _memoCopied = false; _draft = null; _approved.Checked = false; _preview.Clear(); EnableCopies(); }
        private void EnableCopies() { foreach (var button in _copies) button.Enabled = _draft != null && _approved.Checked && ((string)button.Tag != "key" || _draft.SearchKey.Length > 0) && ((string)button.Tag != "memo" || _draft.Memo.Length > 0); }
        private void SaveUrl()
        {
            var value = ExistingTodoBridge.ValidateUrl(_url.Text);
            if (MessageBox.Show(this, "普段使っているToDoのURLとして保存します。\r\n" + value + "\r\n\r\nこの画面から開くサイトを確認してください。", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            _services.ExistingTodoUrl = value; _url.Text = value; InvalidateDraft(); _status.Text = "ToDoのURLをこのPCの設定へ保存した。タスクは変更していない。";
        }
        private string Destination()
        {
            var saved = ExistingTodoBridge.ValidateUrl(_services.ExistingTodoUrl);
            if (ExistingTodoBridge.ValidateUrl(_url.Text) != saved) throw new InvalidOperationException("URLを変更しています。保存してから開く/確認してください。");
            return saved;
        }
        private void OpenTodo()
        {
            var url = Destination();
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            _status.Text = "既存ToDoを通常ブラウザで開く操作を行った。ログイン・保存・スマホ同期の状態は、ToDo画面で確認してください。";
        }
        private void Prepare()
        {
            InvalidateDraft();
            var project = Project(); if (project != null) project = _services.Db.GetSalesProject(project.Id) ?? throw new InvalidOperationException("関連案件がありません。");
            _draft = new TodoTransferDraft(Destination(), project, _title.Text, _date.Value.Date, _notes.Text); _preview.Text = _draft.Preview;
            _approved.Checked = false; EnableCopies(); _status.Text = "右側の全文と転記先を確認してください。コピーしてもタスクは自動登録されない。";
        }
        private void Copy(string field)
        {
            if (_draft == null) throw new InvalidOperationException("転記内容を確認してください。");
            if (Destination() != _draft.Destination) { InvalidateDraft(); throw new InvalidOperationException("転記先が変更されました。内容を確認し直してください。"); }
            Clipboard.SetText(_draft.TextForCopy(field, _approved.Checked));
            if (field == "memo") _memoCopied = true;
            _status.Text = field == "key" ? "検索キーをコピーした。既存ToDoの検索欄へ貼り付ける。" : "コピーした。既存ToDoの対応する欄へ貼り付け、日付・重要・ラベルを確認して保存する。";
        }
        private Button Button(string text, Action action, int width)
        {
            var button = UiStyle.CreateButton(text, false, width); button.Click += (s, e) =>
            { try { action(); } catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception || ex is ExternalException || ex is Microsoft.Data.Sqlite.SqliteException) { _status.Text = ex.Message; } }; return button;
        }
        private sealed class ProjectChoice
        {
            public SalesProject? Project { get; }
            public string Label => Project == null ? "案件を選ばずに使う" : (Project.IsClosed ? "［完了］" : "") + Project.Name;
            public ProjectChoice(SalesProject? project) { Project = project; }
        }
    }
}
