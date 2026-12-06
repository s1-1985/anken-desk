using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    internal sealed class ProjectConsultationHistoryForm : Form
    {
        private readonly AppServices _services;
        private readonly ComboBox _project = new ComboBox { Width = 330, DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = "Name" };
        private readonly TextBox _search = new TextBox { Width = 220 };
        private readonly DataGridView _grid = new DataGridView { Dock = DockStyle.Fill, AutoGenerateColumns = false, ReadOnly = true,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false };
        private readonly TextBox _text = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false };
        private readonly Label _status = new Label { Dock = DockStyle.Fill };
        private ProjectConsultationRecord[] _records = Array.Empty<ProjectConsultationRecord>();
        private Guid? _loadedProject;
        private string _workspace = "";
        private bool _loading;

        public ProjectConsultationHistoryForm(AppServices services, Guid? projectId = null)
        {
            _services = services; UiStyle.Apply(this); Text = "案件の相談履歴"; ClientSize = new Size(1080, 760);
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 5 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 60)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 35)); root.RowStyles.Add(new RowStyle(SizeType.Percent, 65));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
            root.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "案件へ明示保存した相談全文を参照する。回答はすべて未確認・未承認であり、採用済みの方針や正式合意ではない。\r\n本文は正本JSONから表示する。手動変更した表示MDは再生成で上書きしない。" }, 0, 0);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true };
            actions.Controls.Add(_project); actions.Controls.Add(new Label { Text = "検索", AutoSize = true }); actions.Controls.Add(_search);
            actions.Controls.Add(Button("読み直す", Reload, 110));
            actions.Controls.Add(Button("履歴MDを再生成", () => { Store().RefreshProjectConsultations(RequireProject()); Reload(); }, 155));
            root.Controls.Add(actions, 0, 1);
            foreach (var pair in new[] { new[] { "RecordedAt", "保存日時" }, new[] { "Title", "質問（先頭80文字）" }, new[] { "Status", "回答の扱い" } })
                _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = pair[0], HeaderText = pair[1], AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                    SortMode = DataGridViewColumnSortMode.NotSortable });
            root.Controls.Add(_grid, 0, 2); root.Controls.Add(_text, 0, 3); root.Controls.Add(_status, 0, 4); Controls.Add(root);
            _project.DataSource = services.Db.ListSalesProjects().ToList();
            if (projectId.HasValue) _project.SelectedItem = _project.Items.Cast<SalesProject>().FirstOrDefault(p => p.Id == projectId.Value);
            _project.SelectionChangeCommitted += (s, e) => Run(Reload);
            _search.TextChanged += (s, e) => Display();
            _grid.SelectionChanged += (s, e) => { if (!_loading) Run(ShowRecord); };
            Run(Reload);
        }
        private Guid RequireProject()
        {
            var id = (_project.SelectedItem as SalesProject)?.Id;
            if (!id.HasValue || id != _loadedProject || !string.Equals(_workspace, _services.WorkspaceRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("案件または保存先が変わっています。読み直してください。");
            return id.Value;
        }
        private LocalDocumentStore Store()
        {
            RequireProject();
            if (!Directory.Exists(_workspace)) throw new DirectoryNotFoundException("保存ルートがありません。");
            return new LocalDocumentStore(Path.Combine(_workspace, "_案件デスク資料"));
        }
        private void Reload()
        {
            _loadedProject = null; _records = Array.Empty<ProjectConsultationRecord>(); Display();
            _workspace = _services.WorkspaceRoot;
            _loadedProject = (_project.SelectedItem as SalesProject)?.Id ?? throw new InvalidOperationException("案件を選んでください。");
            try { _records = Store().ListProjectConsultations(_loadedProject.Value).ToArray(); Display(); }
            catch { _loadedProject = null; throw; }
        }
        private void Display()
        {
            _loading = true; _text.Clear();
            var words = _search.Text.Split(new[] { ' ', '　', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var records = _records.Where(r => words.All(w => new[] { r.Question, r.Context, r.Response, r.RequestId }
                .Any(v => v.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0))).ToList();
            _grid.DataSource = records; _loading = false;
            _status.Text = "保存済み " + _records.Length + "件 / 表示 " + records.Count + "件。検索はこの案件内だけ。業務への自動反映なし。";
            Run(ShowRecord);
        }
        private void ShowRecord()
        {
            _text.Clear();
            if (_grid.CurrentRow?.DataBoundItem is ProjectConsultationRecord record)
                _text.Text = Store().ReadProjectConsultation(RequireProject(), record.RequestId).Transcript();
        }
        private Button Button(string title, Action action, int width)
        { var b = UiStyle.CreateButton(title, false, width); b.Click += (s, e) => Run(action); return b; }
        private void Run(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is IOException || ex is InvalidDataException
                || ex is UnauthorizedAccessException || ex is SerializationException || ex is FormatException || ex is Microsoft.Data.Sqlite.SqliteException)
            { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
    }
}
