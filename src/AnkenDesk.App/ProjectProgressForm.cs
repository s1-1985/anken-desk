using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    internal sealed class ProjectProgressForm : Form, IProjectScopedView
    {
        private readonly AppServices _services;
        private readonly ComboBox _projects = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = "Name" };
        private readonly CheckBox _closed = new CheckBox { Text = "完了した親案件も表示", AutoSize = true };
        private readonly CheckBox _reminders = new CheckBox { Text = "催促候補だけ", AutoSize = true };
        private readonly TextBox _search = new TextBox { Width = 250 };
        private readonly Label _summary = new Label { Dock = DockStyle.Fill };
        private readonly DataGridView _grid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AutoGenerateColumns = false,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, MultiSelect = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, RowHeadersVisible = false };
        private IReadOnlyList<ProjectProgress> _snapshot = new List<ProjectProgress>();
        // 得意先・親子の情報（進捗の集計には入っていないので、営業案件の一覧から引く）。
        private Dictionary<Guid, SalesProject> _hierarchy = new Dictionary<Guid, SalesProject>();
        private bool _loading;
        private ProjectProgress? Current => (_projects.SelectedItem as ProjectChoice)?.Progress;

        public ProjectProgressForm(AppServices services, Guid? projectId = null)
        {
            _services = services;
            UiStyle.Apply(this);
            Text = "営業案件の進捗・回答催促";
            ClientSize = new Size(1120, 720);
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 5 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 100)); // 集計3行＋得意先・親子の1行
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 110));
            root.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "親案件ごとに、品番×調達先の依頼・回答・客先提出を確認する。\r\n記録済みの状態を表示する。メール受信や単価入力から回答・客先提出を推定しない。親未関連の見積は従来のホームで確認する。" }, 0, 0);
            var select = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3 };
            select.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 75));
            select.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            select.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
            select.Controls.Add(new Label { Text = "営業案件", Dock = DockStyle.Fill }, 0, 0);
            select.Controls.Add(_projects, 1, 0); select.Controls.Add(_closed, 2, 0);
            root.Controls.Add(select, 0, 1);
            root.Controls.Add(_summary, 0, 2);
            AddColumn("ClientName", "得意先", 140);
            AddColumn("PartNumber", "品番", 140);
            AddColumn("SupplierName", "調達先", 150);
            AddColumn("QuoteStatus", "品番の見積状態", 130);
            AddColumn("Request", "依頼記録", 115);
            AddColumn("SentAt", "依頼日", 105, true);
            AddColumn("Response", "調達先回答", 120);
            AddColumn("ReceivedAt", "回答受領日", 105, true);
            AddColumn("ReplyDueDate", "回答期限", 105, true);
            AddColumn("PromisedDate", "回答予定日", 105, true);
            AddColumn("Reminder", "催促", 95);
            root.Controls.Add(_grid, 0, 3);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true };
            actions.Controls.Add(new Label { Text = "検索", AutoSize = true, Padding = new Padding(0, 8, 0, 0) });
            actions.Controls.Add(_search); actions.Controls.Add(_reminders);
            actions.Controls.Add(Button("読み直す", () => Reload(Current?.Project.Id), 110));
            actions.Controls.Add(Button("見積を開く", () => _services.NavigateToAnken?.Invoke(Selected().Quote.Id), 130));
            actions.Controls.Add(Button("催促メールを確認", OpenReminders, 165));
            actions.Controls.Add(Button("調達先をまとめて追加…", OpenSupplierAssignment, 205));
            actions.Controls.Add(Button("調達先別にまとめる…", OpenSupplierReminders, 184));
            actions.Controls.Add(Button("案件のToDo", () => _services.NavigateToTodo?.Invoke(RequireCurrent().Project.Id), 125));
            actions.Controls.Add(Button("案件の相談準備", () => _services.NavigateToConsultation?.Invoke(RequireCurrent().Project.Id), 150));
            root.Controls.Add(actions, 0, 4);
            Controls.Add(root);
            _projects.SelectedIndexChanged += (s, e) => { if (!_loading) Render(); };
            _closed.CheckedChanged += (s, e) => BindProjects(Current?.Project.Id);
            _search.TextChanged += (s, e) => Render();
            _reminders.CheckedChanged += (s, e) => Render();
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.F5) { Run(() => Reload(Current?.Project.Id)); e.Handled = true; } };
            Reload(projectId);
        }

        internal void RefreshProgress(Guid? projectId = null) => Run(() => Reload(projectId ?? Current?.Project.Id));

        void IProjectScopedView.LockProject()
        {
            // 案件画面では上の欄で案件を選ぶので、同じ選択欄を重ねて出さない。
            _projects.Enabled = false;
            _closed.Enabled = false;
            if (_projects.Parent is Control select && select.Parent is TableLayoutPanel root)
            {
                select.Visible = false;
                root.RowStyles[root.GetRow(select)].Height = 0;
            }
        }

        bool IProjectScopedView.ConfirmLeave() => true;

        void IProjectScopedView.RefreshView() => RefreshProgress();

        private void Reload(Guid? id)
        {
            var selected = RowKey(_grid.CurrentRow);
            var column = _grid.CurrentCell?.ColumnIndex ?? 0;
            var firstIndex = _grid.FirstDisplayedScrollingRowIndex;
            // 行が無いのに0を返す実装がある（Monoで確認）ため、行数でも確かめる。
            var first = firstIndex >= 0 && firstIndex < _grid.Rows.Count ? RowKey(_grid.Rows[firstIndex]) : null;
            var horizontalOffset = _grid.HorizontalScrollingOffset;

            // 読取失敗時に古い画面からの操作を続けない。
            _snapshot = new List<ProjectProgress>();
            BindProjects(null);
            _snapshot = _services.Db.ListProjectProgress(DateTime.Today);
            _hierarchy = _services.Db.ListSalesProjects().ToDictionary(p => p.Id);
            if (id.HasValue && _snapshot.Any(p => p.Project.Id == id && p.Project.IsClosed)) _closed.Checked = true;
            BindProjects(id);

            if (_grid.Rows.Count == 0) return;
            var selectedRow = FindRow(selected);
            if (selectedRow != null)
            {
                _grid.CurrentCell = selectedRow.Cells[column];
                selectedRow.Selected = true;
            }

            if (firstIndex >= 0)
            {
                var firstRow = FindRow(first);
                _grid.FirstDisplayedScrollingRowIndex = firstRow?.Index ?? Math.Min(firstIndex, _grid.Rows.Count - 1);
            }

            _grid.HorizontalScrollingOffset = horizontalOffset;
        }

        private static (long QuoteId, long? SupplierId)? RowKey(DataGridViewRow? row)
        {
            return row?.DataBoundItem is ProjectSupplierProgress data
                ? (data.Quote.Id, data.Supplier?.SupplierId)
                : ((long QuoteId, long? SupplierId)?)null;
        }

        private DataGridViewRow? FindRow((long QuoteId, long? SupplierId)? key)
        {
            return key.HasValue ? _grid.Rows.Cast<DataGridViewRow>().FirstOrDefault(row => RowKey(row) == key) : null;
        }

        private void BindProjects(Guid? id)
        {
            _loading = true;
            // 得意先（会社）→案件→中の案件の順に並べる。一覧に無い案件（直後に作られた等）は最後に足す。
            var visible = _snapshot.Where(p => _closed.Checked || !p.Project.IsClosed).ToDictionary(p => p.Project.Id);
            var choices = ProjectTree.Order(visible.Keys.Where(_hierarchy.ContainsKey).Select(k => _hierarchy[k]))
                .Select(n => new ProjectChoice(visible[n.Project.Id], n))
                .Concat(visible.Values.Where(p => !_hierarchy.ContainsKey(p.Project.Id)).Select(p => new ProjectChoice(p, null)))
                .ToList();
            _projects.DataSource = choices;
            if (id.HasValue) _projects.SelectedItem = choices.FirstOrDefault(p => p.Progress.Project.Id == id.Value);
            _loading = false;
            Render();
        }

        private void Render()
        {
            var p = Current;
            var terms = _search.Text.Split(new[] { ' ', '　', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var rows = p?.Details.Where(d => (!_reminders.Checked || d.CanRemind) && terms.All(t =>
                new[] { d.ClientName, d.PartNumber, d.Quote.PartName, d.SupplierName, d.Supplier?.ShortName ?? "", d.Response, d.QuoteStatus }
                    .Any(v => v.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0))).ToList() ?? new List<ProjectSupplierProgress>();
            _grid.DataSource = rows;
            _summary.Text = p == null ? "表示する親案件がない。先に左メニュー「営業案件」で登録・見積との関連付けを行う。" :
                p.Project.Name + (p.Project.IsClosed ? " 【完了・催促対象外】" : " 【進行中】") + "　集計基準: " + p.AsOf.ToString("yyyy/MM/dd")
                + "\r\n品番 " + p.QuoteCount + "件 / 調達先未登録 " + p.WithoutSupplier + "件 / 客先提出済み（状態記録） " + p.Submitted + "件"
                + "\r\n品番×調達先: 回答受領 " + p.Answered + " / 辞退 " + p.Declined + " / 未回答 " + p.Pending + "（うち依頼日未記録 " + p.Unsent + "）"
                + " / 催促候補 " + p.ReminderPairs + " / 回答期限超過の要対応品番 " + p.OverdueQuotes + "件　表示 " + rows.Count + "行"
                + HierarchyLine(p.Project.Id);
        }

        // 得意先と親子の位置。中の案件の品番は合算しない（催促の対象を取り違えないため）。
        private string HierarchyLine(Guid id)
        {
            if (!_hierarchy.TryGetValue(id, out var project)) return "";
            var children = _hierarchy.Values.Count(c => c.ParentId == id);
            var line = "\r\n得意先: " + ProjectTree.CustomerLabel(project);
            if (project.ParentId.HasValue)
            {
                line += " / 親の案件: " + ProjectPaths.PathOf(project.ParentId.Value, _hierarchy);
            }

            if (children > 0)
            {
                line += " / 中の案件 " + children + "件（その品番は、それぞれの案件を選ぶと表示）";
            }

            return line;
        }

        private void OpenSupplierReminders()
        {
            var id = RequireCurrent().Project.Id;
            Reload(id);
            using (var form = new SupplierReminderForm(_services, RequireCurrent())) form.ShowDialog(this);
        }

        private void OpenSupplierAssignment()
        {
            var id = RequireCurrent().Project.Id;
            Reload(id);
            var project = RequireCurrent();
            if (project.Project.Id != id || project.Project.IsClosed)
                throw new InvalidOperationException("進行中の営業案件を選んでください。");
            if (project.QuoteCount == 0)
                throw new InvalidOperationException("先にこの営業案件に見積を登録してください。");
            var suppliers = _services.Db.ListSuppliers();
            if (suppliers.Count == 0)
                throw new InvalidOperationException("先に調達先マスターに調達先を登録してください。");

            using (var form = new ProjectSupplierAssignmentForm(_services.Db, project, suppliers))
            {
                if (form.ShowDialog(this) != DialogResult.OK) return;
                Reload(id);
                MessageBox.Show(this, "新規登録 " + form.AddedCount + "件、登録済み "
                    + (form.SelectedCount - form.AddedCount) + "件。", form.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void OpenReminders()
        {
            var id = RequireCurrent().Project.Id;
            Reload(id); // 別画面での回答・辞退・親完了を反映して候補を再計算する。
            var p = RequireCurrent();
            if (p.ReminderCandidates.Count == 0)
            { MessageBox.Show(this, "現在、この親案件に催促候補はない。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            using (var form = new ReminderBatchForm(_services, p.ReminderCandidates)) form.ShowDialog(this);
            Reload(id);
        }

        private ProjectProgress RequireCurrent() => Current ?? throw new InvalidOperationException("親案件を選んでください。");
        private ProjectSupplierProgress Selected() => _grid.CurrentRow?.DataBoundItem as ProjectSupplierProgress
            ?? throw new InvalidOperationException("一覧から品番を選んでください。");
        private void AddColumn(string property, string title, int width, bool date = false)
        {
            var column = new DataGridViewTextBoxColumn { DataPropertyName = property, HeaderText = title, Width = width,
                SortMode = DataGridViewColumnSortMode.NotSortable };
            if (date) column.DefaultCellStyle.Format = "yyyy/MM/dd";
            _grid.Columns.Add(column);
        }
        private Button Button(string text, Action action, int width)
        { var b = UiStyle.CreateButton(text, false, width); b.Click += (s, e) => Run(action); return b; }
        private void Run(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is Microsoft.Data.Sqlite.SqliteException)
            { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
        private sealed class ProjectChoice
        {
            private readonly ProjectTree.Node? _node;
            public ProjectProgress Progress { get; }
            // 一番上の案件には得意先を添え、中の案件は字下げする。
            public string Name => (_node == null ? "" : _node.Depth == 0 ? "〔" + ProjectTree.CustomerLabel(_node.Project) + "〕" : _node.Indent)
                + (Progress.Project.IsClosed ? "【完了】" : "") + Progress.Project.Name + " / " + Progress.Project.Kind;
            public ProjectChoice(ProjectProgress progress, ProjectTree.Node? node) { Progress = progress; _node = node; }
        }
    }
}
