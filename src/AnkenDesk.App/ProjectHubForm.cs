using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>案件画面のタブ。</summary>
    internal enum ProjectTab
    {
        Overview,
        Progress,
        Mail,
        Documents,
        Memory,
        Consultation,
        ConsultationHistory,
        Todo,
        Cost,
        Questions,
    }

    /// <summary>
    /// 案件画面のタブに入る画面。案件画面が案件を決めるので、画面の中では案件を切り替えさせない。
    /// </summary>
    internal interface IProjectScopedView
    {
        /// <summary>案件の選択欄を操作できなくする（表示は残し、どの案件かを読めるようにする）。</summary>
        void LockProject();

        /// <summary>案件を切り替える・画面を閉じる前に呼ぶ。保存していない入力があれば本人に確かめ、続けてよければ真。</summary>
        bool ConfirmLeave();

        /// <summary>別の画面（見積など）から戻ったときに、最新の記録を表示し直す。</summary>
        void RefreshView();
    }

    /// <summary>
    /// 営業案件を1つ開き、その案件の概要・品番、進捗・催促、確認事項、メール、資料、記憶・判断、相談、ToDoをタブで切り替える。
    /// 各タブの中身は既存の画面をそのまま使い、案件だけを固定する。データ・保存形式は変えない。
    /// タブの中身は、初めて開いたときに作る（すべてを一度に読み込まない）。
    /// </summary>
    internal sealed class ProjectHubForm : Form
    {
        private static readonly (ProjectTab Tab, string Title)[] TabTitles =
        {
            (ProjectTab.Overview, "概要・品番"),
            (ProjectTab.Progress, "進捗・催促"),
            (ProjectTab.Questions, "確認事項"),
            (ProjectTab.Mail, "メール（会話の保全）"),
            (ProjectTab.Documents, "資料"),
            (ProjectTab.Memory, "記憶・判断"),
            (ProjectTab.Consultation, "相談準備"),
            (ProjectTab.ConsultationHistory, "相談履歴"),
            (ProjectTab.Todo, "ToDo"),
            (ProjectTab.Cost, "原価見積"),
        };

        private readonly AppServices _services;
        private readonly ComboBox _project = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, FormattingEnabled = true, MaxDropDownItems = 20 };
        private readonly ComboBox _customer = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = nameof(CustomerFilter.Name) };
        private readonly CheckBox _closed = new CheckBox { Text = "完了した案件も選ぶ", AutoSize = true, Anchor = AnchorStyles.Left };
        private readonly TabControl _tabs = new TabControl { Dock = DockStyle.Fill };
        private readonly Dictionary<ProjectTab, TabPage> _pages = new Dictionary<ProjectTab, TabPage>();
        private readonly Dictionary<ProjectTab, Form> _views = new Dictionary<ProjectTab, Form>();
        private Guid? _projectId;
        private bool _binding;

        public ProjectHubForm(AppServices services, Guid? projectId, ProjectTab tab = ProjectTab.Overview)
        {
            _services = services;
            UiStyle.Apply(this);
            Text = "営業案件";
            ClientSize = new Size(1180, 820);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(12, 12, 12, 4) };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 108));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            // 得意先（会社）で絞り込み、案件は得意先→案件→中の案件の順に並べる（PROJECT_HIERARCHY.md）。
            // 本体の最小幅（1000px）でも案件の欄が十分な幅を持つよう、2段にする：
            //   1段目　得意先［絞り込み］　　　　　　　　［完了した案件も選ぶ］［新しい営業案件］
            //   2段目　案件　［案件の選択（残りの幅すべて）］
            var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 2 };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.RowStyles.Add(new RowStyle(SizeType.Absolute, 52)); // ボタンの高さ40px＋余白
            header.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            var bold = new Font("BIZ UDPGothic", 12F, FontStyle.Bold);
            header.Controls.Add(new Label { Text = "得意先", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = bold }, 0, 0);
            _customer.Font = new Font("BIZ UDPGothic", 12F);
            _customer.Dock = DockStyle.None;
            _customer.Anchor = AnchorStyles.Left;
            _customer.Width = 300;
            header.Controls.Add(_customer, 1, 0);
            header.Controls.Add(_closed, 2, 0);
            var create = UiStyle.CreateButton("新しい営業案件", false, 190);
            create.Click += (s, e) => SwitchTo(null, ProjectTab.Overview);
            header.Controls.Add(create, 3, 0);
            header.Controls.Add(new Label { Text = "案件", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = bold }, 0, 1);
            _project.Font = new Font("BIZ UDPGothic", 12F);
            _project.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _project.Dock = DockStyle.None;
            header.Controls.Add(_project, 1, 1);
            header.SetColumnSpan(_project, 3);
            root.Controls.Add(header, 0, 0);

            _tabs.Font = new Font("BIZ UDPGothic", 11F);
            _tabs.Padding = new Point(18, 8); // タブの見出しを押しやすい高さにする
            foreach (var (key, title) in TabTitles)
            {
                var page = new TabPage(title) { BackColor = UiStyle.Background };
                _pages[key] = page;
                _tabs.TabPages.Add(page);
            }

            _tabs.SelectedIndexChanged += (s, e) => EnsureView(ActiveTab);
            root.Controls.Add(_tabs, 0, 1);
            Controls.Add(root);

            _project.Format += (s, e) =>
            {
                if (e.ListItem is ProjectTree.Node n)
                    e.Value = n.Indent + (n.Project.IsClosed ? "【完了】" : "【進行中】") + n.Project.Name + "　/ " + n.Project.Kind + " / 品番 " + n.Project.QuoteCount + "件"
                        + (n.Depth == 0 && Filter == null ? "　/ " + ProjectTree.CustomerLabel(n.Project) : "");
            };
            _project.SelectionChangeCommitted += (s, e) =>
            {
                var chosen = (_project.SelectedItem as ProjectTree.Node)?.Project.Id;
                if (chosen != _projectId && !SwitchTo(chosen, ActiveTab)) BindProjects(); // 取りやめたら元の案件の表示に戻す
            };
            _closed.CheckedChanged += (s, e) => { if (!_binding) BindProjects(); };
            _customer.SelectionChangeCommitted += (s, e) => { if (!_binding) BindProjects(); };
            FormClosing += (s, e) => { if (!ConfirmLeaveAll()) e.Cancel = true; };

            _projectId = projectId;
            var project = projectId.HasValue ? _services.Db.GetSalesProject(projectId.Value) : null;
            if (project == null) _projectId = null;
            if (project?.IsClosed == true) _closed.Checked = true;
            BindCustomers(project?.CustomerId);
            BindProjects();
            ShowTab(tab);
        }

        /// <summary>表示中の営業案件。新規（未保存）のときはnull。</summary>
        public Guid? ProjectId => _projectId;

        private ProjectTab ActiveTab => _pages.Where(p => p.Value == _tabs.SelectedTab).Select(p => p.Key).DefaultIfEmpty(ProjectTab.Overview).First();

        /// <summary>タブを切り替える。</summary>
        public void ShowTab(ProjectTab tab)
        {
            _tabs.SelectedTab = _pages[tab];
            EnsureView(tab); // 画面の表示前はSelectedIndexChangedが来ないことがあるので、ここでも作る（作成済みなら何もしない）
        }

        /// <summary>
        /// 別の案件へ切り替える（nullは新規）。保存していない入力があれば確かめ、取りやめたら偽を返す。
        /// </summary>
        public bool SwitchTo(Guid? projectId, ProjectTab tab)
        {
            if (projectId == _projectId && projectId.HasValue)
            {
                ShowTab(tab);
                return true;
            }

            if (!ConfirmLeaveAll()) return false;
            DisposeViews();
            _projectId = projectId;
            var target = projectId.HasValue ? _services.Db.GetSalesProject(projectId.Value) : null;
            if (target?.IsClosed == true) _closed.Checked = true;
            if (target != null && Filter != null && !Filter.Matches(target)) FollowCustomerOf(target); // 絞り込みの外の案件を開くときは、その得意先に合わせる
            BindProjects();
            ShowTab(tab);
            return true;
        }

        /// <summary>表示中のタブを最新の記録で表示し直す（見積などから戻ったとき）。</summary>
        public void RefreshActive()
        {
            BindProjects();
            if (_views.TryGetValue(ActiveTab, out var view) && view is IProjectScopedView scoped) scoped.RefreshView();
        }

        private void BindProjects()
        {
            _binding = true;
            try
            {
                var filter = Filter;
                var projects = ProjectTree.Order(_services.Db.ListSalesProjects()
                    .Where(p => (_closed.Checked || !p.IsClosed || p.Id == _projectId) && (filter == null || filter.Matches(p) || p.Id == _projectId)));
                _project.DataSource = projects;
                _project.SelectedItem = projects.FirstOrDefault(p => p.Project.Id == _projectId);
                if (_projectId == null) _project.SelectedIndex = -1;
                Text = _projectId == null ? "営業案件（新規）" : "営業案件：" + ((_project.SelectedItem as ProjectTree.Node)?.Project.Name ?? "");
            }
            finally
            {
                _binding = false;
            }
        }

        private CustomerFilter? Filter => _customer.SelectedItem as CustomerFilter is { All: false } f ? f : null;

        // 案件の得意先に絞り込みを合わせる（未設定の案件なら「得意先未設定」）。
        private void FollowCustomerOf(SalesProject project) => BindCustomers(project.CustomerId, !project.CustomerId.HasValue);

        private void BindCustomers(long? select, bool selectUnset = false)
        {
            var wasBinding = _binding;
            _binding = true;
            try
            {
                var keep = select.HasValue ? select : (_customer.SelectedItem as CustomerFilter)?.Id;
                var keepUnset = selectUnset || (!select.HasValue && (_customer.SelectedItem as CustomerFilter)?.Unset == true);
                var items = new List<CustomerFilter> { CustomerFilter.Everyone() };
                items.AddRange(_services.Db.ListCustomers().Select(c => new CustomerFilter(c.Id, c.Name + "（案件 " + c.ProjectCount + "）")));
                items.Add(CustomerFilter.NotSet());
                _customer.DataSource = items;
                _customer.DisplayMember = nameof(CustomerFilter.Name);
                _customer.SelectedItem = keepUnset ? items.Last() : items.FirstOrDefault(i => !i.All && !i.Unset && i.Id == keep) ?? items[0];
            }
            finally
            {
                _binding = wasBinding;
            }
        }

        private void EnsureView(ProjectTab tab)
        {
            if (_views.ContainsKey(tab)) return;
            var page = _pages[tab];
            page.Controls.Clear();
            if (!_projectId.HasValue && tab != ProjectTab.Overview)
            {
                // 未保存の新規案件には、記録を結び付ける先がまだ無い
                page.Controls.Add(new Label
                {
                    Dock = DockStyle.Fill,
                    Padding = new Padding(16),
                    Text = _services.Db.ListSalesProjects().Count == 0
                        ? "営業案件がまだありません。「概要・品番」で案件名を入力して保存してください。"
                        : "上の欄で営業案件を選ぶか、「概要・品番」で新しい営業案件を保存してください。",
                });
                return;
            }

            var view = CreateView(tab);
            if (view is IProjectScopedView scoped) scoped.LockProject();
            _views[tab] = view;
            EmbeddedForm.Host(page, view);
        }

        private Form CreateView(ProjectTab tab)
        {
            var id = _projectId;
            switch (tab)
            {
                case ProjectTab.Overview:
                    var overview = new SalesProjectsForm(_services, id, true, Filter?.Id);
                    overview.ProjectSaved += OnProjectSaved;
                    overview.OpenProjectRequested += other => SwitchTo(other, ProjectTab.Overview);
                    return overview;
                case ProjectTab.Progress:
                    return new ProjectProgressForm(_services, id);
                case ProjectTab.Mail:
                    return new MailTrackingForm(_services, id);
                case ProjectTab.Documents:
                    return new LocalDocumentsForm(_services, id, true);
                case ProjectTab.Memory:
                    return new ProjectMemoryForm(_services, id);
                case ProjectTab.Consultation:
                    return new ProjectConsultationForm(_services, id);
                case ProjectTab.ConsultationHistory:
                    return new ProjectConsultationHistoryForm(_services, id);
                case ProjectTab.Questions:
                    return new ProjectQuestionsForm(_services, id!.Value); // 新規（未保存）の案件では作らない（EnsureView）
                case ProjectTab.Cost:
                    return new CostScenarioListForm(_services, CostOrigin.ForProject(id!.Value, _services.Db.GetSalesProject(id.Value)?.Name ?? "")); // 新規（未保存）の案件では作らない（EnsureView）
                default:
                    return new ExistingTodoForm(_services, id);
            }
        }

        // 概要で保存したとき。新規なら、その案件を表示中にする（概要の画面はそのまま使い、他のタブは開いたときに作る）。
        private void OnProjectSaved(Guid id)
        {
            var created = _projectId != id;
            _projectId = id;
            BindCustomers(null); // 件数と、得意先を変えたときの絞り込みを合わせる
            var saved = _services.Db.GetSalesProject(id);
            if (saved != null && Filter != null && !Filter.Matches(saved)) FollowCustomerOf(saved);
            BindProjects();
            if (!created) return;
            foreach (var tab in _views.Keys.Where(t => t != ProjectTab.Overview).ToList())
            {
                _pages[tab].Controls.Remove(_views[tab]);
                _views[tab].Dispose();
                _views.Remove(tab);
            }

            foreach (var page in _pages.Where(p => p.Key != ProjectTab.Overview)) page.Value.Controls.Clear();
        }

        /// <summary>保存していない入力があるタブを確かめる。取りやめたら偽（そのタブを表示する）。</summary>
        public bool ConfirmLeave() => ConfirmLeaveAll();

        private bool ConfirmLeaveAll()
        {
            foreach (var pair in _views)
            {
                if (!(pair.Value is IProjectScopedView scoped)) continue;
                if (scoped.ConfirmLeave()) continue;
                _tabs.SelectedTab = _pages[pair.Key]; // 入力の残っているタブを見せる
                return false;
            }

            return true;
        }

        private void DisposeViews()
        {
            foreach (var pair in _views.ToList())
            {
                _pages[pair.Key].Controls.Remove(pair.Value);
                pair.Value.Dispose();
            }

            _views.Clear();
            foreach (var page in _pages.Values) page.Controls.Clear();
        }

        /// <summary>上の欄の得意先の絞り込み。「すべて」「得意先未設定」と、各得意先。</summary>
        private sealed class CustomerFilter
        {
            public CustomerFilter(long? id, string name, bool all = false, bool unset = false)
            {
                Id = id;
                Name = name;
                All = all;
                Unset = unset;
            }

            public long? Id { get; }

            public string Name { get; }

            public bool All { get; }

            public bool Unset { get; }

            public static CustomerFilter Everyone() => new CustomerFilter(null, "すべての得意先", all: true);

            public static CustomerFilter NotSet() => new CustomerFilter(null, "（" + ProjectTree.NoCustomer + "）", unset: true);

            public bool Matches(SalesProject p) => All || (Unset ? !p.CustomerId.HasValue : p.CustomerId == Id);
        }
    }
}
