using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>親営業案件を登録し、既存の品番別見積を関連付ける。既存フォルダは操作しない。</summary>
    internal sealed class SalesProjectsForm : Form, IProjectScopedView
    {
        private readonly AppServices _services;
        private readonly ListBox _projects = new ListBox { Dock = DockStyle.Fill, DisplayMember = "Name" };
        private readonly TextBox _name = new TextBox { Dock = DockStyle.Fill, MaxLength = 200 };
        private readonly ComboBox _kind = new ComboBox { Dock = DockStyle.Fill, MaxLength = 100 };
        private readonly TextBox _purpose = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, MaxLength = 8000 };
        // 戦略・制約（DECISIONS.md 21）。案件名だけで始め、分かった順に書き足す。書き換えたら理由を尋ね、履歴に残す。
        private readonly TextBox _strategy = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, MaxLength = 8000 };
        private readonly TextBox _constraints = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, MaxLength = 8000 };
        private readonly DataGridView _policy = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
            AllowUserToDeleteRows = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoGenerateColumns = false, RowHeadersVisible = false };
        private readonly TextBox _policyDetail = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
        private IReadOnlyList<ProjectPolicyChange> _policyChanges = new List<ProjectPolicyChange>();
        // 完了・再開は、結果・理由・教訓を記録するダイアログで行う（DECISIONS.md 14）。保存の対象にはしない。
        private readonly Label _state = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        private readonly Button _closeOrReopen = UiStyle.CreateButton("完了にする…", false, 170);
        private readonly Button _pin = UiStyle.CreateButton("☆ ホームに固定", false, 190);
        private readonly Label _folder = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        private readonly Button _makeFolder = UiStyle.CreateButton("フォルダを作る…", false, 160);
        private readonly Button _openFolder = UiStyle.CreateButton("フォルダを開く", false, 150);
        private readonly Button _addFolder = UiStyle.CreateButton("フォルダを足す…", false, 150);
        private readonly DataGridView _events = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
            AllowUserToDeleteRows = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoGenerateColumns = false, RowHeadersVisible = false, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells };
        private readonly Label _current = new Label { Dock = DockStyle.Fill };
        private readonly DataGridView _quotes = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
            AllowUserToDeleteRows = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoGenerateColumns = false, RowHeadersVisible = false };
        private readonly ComboBox _unassigned = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = "Label" };
        private readonly ComboBox _customer = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = nameof(CustomerChoice.Name) };
        private readonly Label _customerNote = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        private readonly Label _parent = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        private readonly DateTimePicker _due = new DateTimePicker { Width = 200, MinimumSize = new Size(200, 0), Anchor = AnchorStyles.Left, Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy/MM/dd", ShowCheckBox = true, Checked = false };
        private readonly DataGridView _parts = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
            AllowUserToDeleteRows = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoGenerateColumns = false, RowHeadersVisible = false };
        private readonly TextBox _partNumber = new TextBox { Dock = DockStyle.Fill, MaxLength = 100 };
        private readonly TextBox _partName = new TextBox { Dock = DockStyle.Fill, MaxLength = 200 };
        private readonly Button _importParts = UiStyle.CreateButton("複数品番を貼り付け…", false, 186);
        private readonly Button _quoteFromPart = UiStyle.CreateButton("選んだ品番で見積を作る…", false, 218);
        private readonly ListBox _children = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, FormattingEnabled = true };
        // 過去の理由・教訓（同じ得意先・種類、DECISIONS.md 14 の再利用）
        private readonly DataGridView _lessons = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
            AllowUserToDeleteRows = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, RowHeadersVisible = false };
        private TabPage? _lessonsPage;
        private TabPage? _eventsPage;
        private IReadOnlyList<SalesProject> _lessonProjects = new List<SalesProject>();
        private IReadOnlyList<ProjectEvent> _lessonEvents = new List<ProjectEvent>();
        private IReadOnlyList<ProjectLesson> _shownLessons = new List<ProjectLesson>();
        private readonly TabControl _lowerTabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(14, 6) };
        private readonly long? _defaultCustomer;
        private SalesProject? _active;
        private bool _dirty;
        private bool _loading;

        public SalesProjectsForm(AppServices services)
            : this(services, null, false)
        {
        }

        /// <summary>
        /// singleProjectが真のときは、案件画面の「概要・品番」として1案件だけを表示する（案件の一覧と、他の画面への移動ボタンは出さない。案件画面のタブが代わりになる）。
        /// projectIdがnullなら新規として開く。
        /// </summary>
        public SalesProjectsForm(AppServices services, Guid? projectId, bool singleProject)
            : this(services, projectId, singleProject, null)
        {
        }

        /// <summary>defaultCustomerIdは、新規のときに最初から選んでおく得意先（案件画面で得意先を絞り込んでいるとき）。</summary>
        public SalesProjectsForm(AppServices services, Guid? projectId, bool singleProject, long? defaultCustomerId)
        {
            _services = services;
            _defaultCustomer = defaultCustomerId;
            UiStyle.Apply(this);
            Text = "営業案件（親）";
            ClientSize = new Size(1000, 760);
            _projects.FormattingEnabled = true;
            _projects.Format += (s, e) =>
            {
                if (e.ListItem is ProjectTree.Node node)
                    e.Value = node.Indent + (node.Project.IsClosed ? "【完了】" : "【進行中】") + node.Project.Name + " / " + node.Project.Kind + " / " + node.Project.QuoteCount + "件"
                        + (node.Depth == 0 ? " / " + ProjectTree.CustomerLabel(node.Project) : "");
            };
            // 種類は登録制（schema 12）。DBの一覧を候補に出す。一覧に無い種類も入力できる（従来どおり）。
            _kind.Items.AddRange(_services.Db.ListProjectKinds().Cast<object>().ToArray());
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 4 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
            // 上段（入力欄）は高さを固定する。割合にすると、狭い画面（1366×768など）で
            // 目的・戦略・制約の複数行欄と状態の行が潰れて消えた（2026-12-14の自動確認の写真）。
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 480));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            // 画面が低いときは潰さずに縦スクロールさせる（下段の品番一覧にも最低200pxを残す）
            AutoScrollMinSize = new Size(0, 32 + 60 + 480 + 45 + 200);
            root.Controls.Add(new Label { Dock = DockStyle.Fill,
                Text = "案件名を入力して「保存」したあと、「品番を登録」で見積を1品番ずつ追加できます。\r\n登録済みの見積も関連付けできます。既存の見積・価格・フォルダは移動しません。" }, 0, 0);

            var upper = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
            upper.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
            upper.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65));
            var selection = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, 12, 0) };
            selection.Controls.Add(_projects);
            var selectionActions = Actions();
            selectionActions.Height = 140;
            var open = Button("選択した案件を開く", () =>
            {
                var project = (_projects.SelectedItem as ProjectTree.Node)?.Project;
                if (project != null && ConfirmDiscard()) LoadProject(_services.Db.GetSalesProject(project.Id));
            }, 185);
            selectionActions.Controls.Add(open);
            selectionActions.Controls.Add(Button("新規", () => { if (ConfirmDiscard()) LoadProject(null); }, 75));
            selectionActions.Controls.Add(Button("資料", () =>
            {
                if (_active == null) throw new InvalidOperationException("先に営業案件を保存して開いてください。");
                if (ConfirmDiscard()) _services.NavigateToDocuments?.Invoke(_active.Id);
            }, 85));
            selectionActions.Controls.Add(Button("記憶", () =>
            {
                if (_active == null) throw new InvalidOperationException("先に営業案件を保存して開いてください。");
                if (ConfirmDiscard()) _services.NavigateToMemory?.Invoke(_active.Id);
            }, 85));
            selectionActions.Controls.Add(Button("ToDo", () =>
            {
                if (_active == null) throw new InvalidOperationException("先に営業案件を保存して開いてください。");
                if (ConfirmDiscard()) _services.NavigateToTodo?.Invoke(_active.Id);
            }, 85));
            selectionActions.Controls.Add(Button("進捗・催促", () =>
            {
                if (_active == null) throw new InvalidOperationException("先に営業案件を保存して開いてください。");
                if (ConfirmDiscard()) _services.NavigateToProgress?.Invoke(_active.Id);
            }, 115));
            selection.Controls.Add(selectionActions);
            selectionActions.Controls.Add(Button("相談準備", () =>
            {
                if (_active == null) throw new InvalidOperationException("先に営業案件を保存して開いてください。");
                if (ConfirmDiscard()) _services.NavigateToConsultation?.Invoke(_active.Id);
            }, 115));
            upper.Controls.Add(selection, 0, 0);

            var editor = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 9 };
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 95));
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            editor.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            editor.Controls.Add(Caption("案件名"), 0, 0); editor.Controls.Add(_name, 1, 0);
            var customerRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0) };
            customerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            customerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            customerRow.Controls.Add(_customer, 0, 0); customerRow.Controls.Add(_customerNote, 1, 0);
            editor.Controls.Add(Caption("得意先"), 0, 1); editor.Controls.Add(customerRow, 1, 1);
            editor.Controls.Add(Caption("親の案件"), 0, 2); editor.Controls.Add(_parent, 1, 2);
            var kindRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0) };
            kindRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            kindRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
            kindRow.Controls.Add(_kind, 0, 0);
            kindRow.Controls.Add(Button("種類の登録…", EditKinds, 160), 1, 0);
            editor.Controls.Add(Caption("種別"), 0, 3); editor.Controls.Add(kindRow, 1, 3);
            editor.Controls.Add(Caption("期限"), 0, 4); editor.Controls.Add(_due, 1, 4);
            editor.Controls.Add(Caption("目的・方針"), 0, 5); editor.Controls.Add(BuildPolicyFields(), 1, 5);
            editor.Controls.Add(Caption("状態"), 0, 6); editor.Controls.Add(_state, 1, 6);
            var save = UiStyle.CreateButton("保存", true, 120);
            save.Click += (s, e) => Run(SaveProject);
            _closeOrReopen.Click += (s, e) => Run(CloseOrReopen);
            var saveRow = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0), WrapContents = false };
            saveRow.Controls.Add(save);
            saveRow.Controls.Add(_closeOrReopen);
            _pin.Click += (s, e) => Run(TogglePin);
            saveRow.Controls.Add(_pin);
            editor.Controls.Add(Caption("フォルダ"), 0, 7); editor.Controls.Add(BuildFolderRow(), 1, 7);
            editor.Controls.Add(saveRow, 1, 8);
            upper.Controls.Add(editor, 1, 0);
            root.Controls.Add(upper, 0, 1);
            root.Controls.Add(_current, 0, 2);

            var lower = new TabPage("見積のある品番") { BackColor = UiStyle.Background };
            foreach (var column in new[] { new[] { "ClientName", "得意先・種別" }, new[] { "PartNumber", "品番" }, new[] { "PartName", "品名" }, new[] { "Status", "見積状態" } })
                _quotes.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = column[0], HeaderText = column[1], AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            lower.Controls.Add(_quotes);
            var links = new TableLayoutPanel { Dock = DockStyle.Top, Height = 50, ColumnCount = 2 };
            links.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            links.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
            links.Controls.Add(_unassigned, 0, 0);
            links.Controls.Add(Button("この見積を関連付ける", LinkSelected, 190), 1, 0);
            lower.Controls.Add(links);
            var quoteActions = Actions();
            // 1行に収まるときは1行分の高さにする（幅が足りないときだけ折り返して高くなる）。
            // 常に2行分（96）とると、上の品番一覧が3行ほどしか見えなかった。
            quoteActions.AutoScroll = false;
            quoteActions.AutoSize = true;
            quoteActions.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            quoteActions.Padding = new Padding(0, 4, 0, 4);
            quoteActions.Controls.Add(Button("品番を登録", RegisterQuote, 140));
            quoteActions.Controls.Add(Button("見積を開く", OpenQuote, 140));
            quoteActions.Controls.Add(Button("関連を解除", UnlinkSelected, 140));
            quoteActions.Controls.Add(Button("読み直す", () => { if (ConfirmDiscard()) { ReloadList(_active?.Id); LoadProject(_active == null ? null : _services.Db.GetSalesProject(_active.Id)); } }, 140));
            lower.Controls.Add(quoteActions);
            _lowerTabs.TabPages.Add(lower);
            _lowerTabs.TabPages.Add(BuildPartsPage());
            _lowerTabs.TabPages.Add(BuildChildrenPage());
            _lowerTabs.TabPages.Add(BuildPolicyPage());
            _lowerTabs.TabPages.Add(_eventsPage = BuildEventsPage());
            _lowerTabs.TabPages.Add(_lessonsPage = BuildLessonsPage());
            root.Controls.Add(_lowerTabs, 0, 3);
            Controls.Add(root);
            _name.TextChanged += (s, e) => { if (!_loading) _dirty = true; };
            _kind.TextChanged += (s, e) => { if (!_loading) { _dirty = true; ShowLessons(); } };
            _purpose.TextChanged += (s, e) => { if (!_loading) _dirty = true; };
            _strategy.TextChanged += (s, e) => { if (!_loading) _dirty = true; };
            _constraints.TextChanged += (s, e) => { if (!_loading) _dirty = true; };
            _customer.SelectedIndexChanged += (s, e) => { if (!_loading) { _dirty = true; ShowLessons(); } };
            _due.ValueChanged += (s, e) => { if (!_loading) _dirty = true; };
            if (singleProject)
            {
                selection.Visible = false;
                upper.ColumnStyles[0] = new ColumnStyle(SizeType.Absolute, 0);
                upper.ColumnStyles[1] = new ColumnStyle(SizeType.Percent, 100);
            }

            ReloadList(projectId);
            LoadProject(projectId.HasValue ? _services.Db.GetSalesProject(projectId.Value) : null);
        }

        /// <summary>保存した（新規作成を含む）営業案件のID。案件画面が表示を合わせるのに使う。</summary>
        public event Action<Guid>? ProjectSaved;

        /// <summary>
        /// 親の案件・子の案件を開くとき。案件画面はこれで表示する案件を切り替える。
        /// 受け手が無い（単独の画面）ときは、この画面で開く。
        /// </summary>
        public event Action<Guid>? OpenProjectRequested;

        void IProjectScopedView.LockProject()
        {
            // 1案件表示では一覧を出していないので、ここで止めるものはない
        }

        bool IProjectScopedView.ConfirmLeave() => ConfirmDiscard();

        void IProjectScopedView.RefreshView()
        {
            if (!HasPendingInput) LoadProject(_active == null ? null : _services.Db.GetSalesProject(_active.Id));
            else RefreshQuotes();
        }

        private void SaveProject()
        {
            var customer = (_customer.SelectedItem as CustomerChoice)?.Id;
            DateTime? due = _due.Checked ? _due.Value.Date : (DateTime?)null;
            if (_active == null)
                _active = _services.Db.AddSalesProject(_name.Text, _kind.Text, _purpose.Text, _strategy.Text, _constraints.Text, customer, null, due, DateTimeOffset.Now);
            else
            {
                // 子の案件の得意先は親に合わせる（画面では変えられない）ので、今の得意先のまま保存する
                if (_active.ParentId.HasValue) customer = _active.CustomerId;
                // 戦略・制約を書き換えた（消した）ときだけ、理由を尋ねる。空から書き始めたときは尋ねない
                var reason = "";
                if (ProjectPolicy.NeedsReason(_active.Strategy, _strategy.Text, _active.Constraints, _constraints.Text))
                {
                    var fields = new List<string>();
                    if (ProjectPolicy.NeedsReason(_active.Strategy, _strategy.Text, "", "")) fields.Add(ProjectPolicy.Label(ProjectPolicy.Strategy));
                    if (ProjectPolicy.NeedsReason("", "", _active.Constraints, _constraints.Text)) fields.Add(ProjectPolicy.Label(ProjectPolicy.Constraints));
                    using (var dialog = new PolicyReasonDialog(_active.Name, string.Join("、", fields)))
                    {
                        if (dialog.ShowDialog(this) != DialogResult.OK) return; // 保存しない（入力は残す）
                        reason = dialog.Reason;
                    }
                }
                _services.Db.UpdateSalesProject(_active.Id, _active.Revision, _name.Text, _kind.Text, _purpose.Text, _strategy.Text, _constraints.Text, reason,
                    _active.IsClosed, customer, due, DateTimeOffset.Now);
                _active = _services.Db.GetSalesProject(_active.Id);
            }
            ReloadList(_active!.Id);
            LoadProject(_active);
            ProjectSaved?.Invoke(_active.Id);
        }

        private void ReloadList(Guid? selected)
        {
            var projects = ProjectTree.Order(_services.Db.ListSalesProjects());
            _projects.DataSource = projects;
            if (selected.HasValue) _projects.SelectedItem = projects.FirstOrDefault(p => p.Project.Id == selected.Value);
        }

        private void LoadProject(SalesProject? project)
        {
            _loading = true;
            _active = project;
            _name.Text = project?.Name ?? "";
            _kind.Text = project?.Kind ?? "";
            _purpose.Text = project?.Purpose ?? "";
            _strategy.Text = project?.Strategy ?? "";
            _constraints.Text = project?.Constraints ?? "";
            ShowState(project);
            ShowFolder(project);
            BindCustomers(project == null ? _defaultCustomer : project.CustomerId);
            var isChild = project?.ParentId.HasValue == true;
            _customer.Enabled = !isChild;
            _customerNote.Text = isChild ? "（親の案件に合わせる）" : project != null && project.ChildCount > 0 ? "（中の案件にも同じ得意先が付く）" : "";
            var parent = isChild ? _services.Db.GetSalesProject(project!.ParentId!.Value) : null;
            _parent.Text = isChild ? (parent?.Name ?? "（見つかりません）") : "なし（得意先の直下）";
            // 日付を先に入れる（日付を変えるとチェックが付き直すことがあるため、チェックは最後に合わせる）
            _due.Value = project?.DueDate ?? DateTime.Today;
            _due.Checked = project?.DueDate.HasValue == true;
            _partNumber.Text = ""; // 入力途中の品番は、その案件のものなので持ち越さない
            _partName.Text = "";
            _loading = false;
            _dirty = false;
            RefreshQuotes();
        }

        public void RefreshQuotes()
        {
            _quotes.DataSource = _active == null ? new List<AnkenRecord>() : new List<AnkenRecord>(_services.Db.ListProjectQuotes(_active.Id));
            var links = _services.Db.ListQuoteProjectLinks();
            _unassigned.DataSource = _services.Db.ListAnkens().Where(a => !links.ContainsKey(a.Id)).Select(a => new QuoteChoice(a)).ToList();
            _unassigned.Enabled = _active != null;
            _current.Text = _active == null ? "新規営業案件：先に名前を入力して保存する。" :
                "表示中：" + _active.Name + (_active.IsClosed ? "　【完了】" : "　【進行中】") + "　得意先：" + ProjectTree.CustomerLabel(_active)
                + (_active.DueDate.HasValue ? "　期限：" + _active.DueDate.Value.ToString("yyyy/MM/dd") : "")
                + "　見積のある品番：" + _quotes.Rows.Count + "件";
            RefreshParts();
            RefreshChildren();
            RefreshPolicy();
            RefreshEvents();
            RefreshLessons();
        }

        private void LinkSelected()
        {
            if (_active == null) throw new InvalidOperationException("先に営業案件を保存して開いてください。");
            var quote = _unassigned.SelectedItem as QuoteChoice;
            if (quote == null) throw new InvalidOperationException("未関連の品番別見積を選んでください。");
            if (MessageBox.Show(this, "「" + quote.Label + "」を「" + _active.Name + "」へ関連付けます。よろしいですか？", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            _services.Db.LinkQuoteToProject(_active.Id, quote.Record.Id, DateTimeOffset.Now);
            RefreshQuotes(); ReloadList(_active.Id);
        }

        private void RegisterQuote() => RegisterQuote(null);

        private void RegisterQuote(ProjectPart? source)
        {
            if (_active == null || _dirty)
                throw new InvalidOperationException("先に営業案件の内容を「保存」してください。");
            var project = _services.Db.GetSalesProject(_active.Id);
            if (project == null || project.IsClosed)
                throw new InvalidOperationException("指定の営業案件が見つからないか、完了済みです。営業案件を確認してください。");

            using (var register = new RegisterForm(_services, parentProject: project, sourcePart: source))
            {
                if (register.ShowDialog(this) != DialogResult.OK) return;
            }

            ReloadList(project.Id);
            LoadProject(_services.Db.GetSalesProject(project.Id));
        }

        private void UnlinkSelected()
        {
            if (_active == null) return;
            var quote = SelectedQuote();
            if (MessageBox.Show(this, "品番「" + quote.PartNumber + "」との関連を解除します。見積やファイルは削除しません。よろしいですか？", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            if (!_services.Db.UnlinkQuoteFromProject(_active.Id, quote.Id))
                throw new InvalidOperationException("関連が既に変更されています。読み直してください。");
            RefreshQuotes(); ReloadList(_active.Id);
        }

        private void OpenQuote()
        {
            var quote = SelectedQuote();
            if (!ConfirmDiscard()) return;
            if (HasPendingInput) LoadProject(_active == null ? null : _services.Db.GetSalesProject(_active.Id));
            _services.NavigateToAnken?.Invoke(quote.Id);
        }

        private AnkenRecord SelectedQuote() => _quotes.CurrentRow?.DataBoundItem as AnkenRecord
            ?? throw new InvalidOperationException("関連する品番別見積を一覧から選んでください。");

        private void BindCustomers(long? selected)
        {
            var choices = new List<CustomerChoice> { new CustomerChoice(null, "（未設定）") };
            choices.AddRange(_services.Db.ListCustomers().Select(c => new CustomerChoice(c.Id, c.Name)));
            _customer.DataSource = choices;
            _customer.DisplayMember = nameof(CustomerChoice.Name);
            _customer.SelectedItem = choices.FirstOrDefault(c => c.Id == selected) ?? choices[0];
        }

        private void EditKinds()
        {
            string? renamed;
            using (var kinds = new ProjectKindsForm(_services))
            {
                kinds.ShowDialog(this);
                renamed = kinds.Renamed(_kind.Text.Trim());
            }

            // 種類の名前を変えたら、保存していない入力があっても、種別欄をその新しい名前に合わせる（古い名前を書き戻さない）
            var text = renamed ?? _kind.Text;
            var wasLoading = _loading;
            _loading = true;
            _kind.Items.Clear();
            _kind.Items.AddRange(_services.Db.ListProjectKinds().Cast<object>().ToArray());
            _kind.Text = text;
            _loading = wasLoading;
            if (_active != null && !HasPendingInput)
            {
                // 種類の名前を変えると、案件の種別もそろう。保存していない入力が無ければ読み直す
                LoadProject(_services.Db.GetSalesProject(_active.Id));
            }
        }

        // ---- 品番だけ（見積なし） ----

        private TabPage BuildPartsPage()
        {
            var page = new TabPage("品番だけ（見積なし）") { BackColor = UiStyle.Background };
            _parts.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(ProjectPart.PartNumber), HeaderText = "品番", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            _parts.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(ProjectPart.PartName), HeaderText = "品名", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            page.Controls.Add(_parts);
            var input = new TableLayoutPanel { Dock = DockStyle.Top, Height = 50, ColumnCount = 5 };
            input.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 50));
            input.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
            input.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 50));
            input.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
            input.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
            input.Controls.Add(Caption("品番"), 0, 0); input.Controls.Add(_partNumber, 1, 0);
            input.Controls.Add(Caption("品名"), 2, 0); input.Controls.Add(_partName, 3, 0);
            input.Controls.Add(Button("品番を追加", AddPart, 140), 4, 0);
            page.Controls.Add(input);
            var help = new Label { Dock = DockStyle.Top, Height = 30, Text = "見積の無い品番を、この案件に置きます（品質・納期の相談など）。同じ品番を、ほかの案件にも置けます。" };
            page.Controls.Add(help);
            var actions = Actions();
            actions.Height = 56;
            _importParts.Click += (s, e) => Run(ImportParts);
            _quoteFromPart.Click += (s, e) => Run(QuoteFromPart);
            actions.Controls.Add(_importParts);
            actions.Controls.Add(_quoteFromPart);
            actions.Controls.Add(Button("選んだ品番を外す", RemovePart, 180));
            page.Controls.Add(actions);
            return page;
        }

        private void RefreshParts()
        {
            _parts.DataSource = _active == null ? new List<ProjectPart>() : new List<ProjectPart>(_services.Db.ListProjectParts(_active.Id));
            _partNumber.Enabled = _partName.Enabled = _active != null;
            _importParts.Enabled = _active != null;
            _quoteFromPart.Enabled = _active != null && !_active.IsClosed;
        }

        private void QuoteFromPart()
        {
            var part = _parts.CurrentRow?.DataBoundItem as ProjectPart
                ?? throw new InvalidOperationException("見積を作る品番を一覧から選んでください。");
            if (HasPendingInput) throw new InvalidOperationException("入力中の内容を保存するかクリアしてから、見積を作ってください。");
            RegisterQuote(part);
        }

        private void ImportParts()
        {
            if (_active == null) return;
            using (var dialog = new ProjectPartImportForm(_services.Db, _active))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                RefreshParts();
                MessageBox.Show(this, dialog.AddedCount + "件の品番を登録しました。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void AddPart()
        {
            if (_active == null) throw new InvalidOperationException("先に営業案件を保存して開いてください。");
            _services.Db.AddProjectPart(_active.Id, _partNumber.Text, _partName.Text, DateTimeOffset.Now);
            _partNumber.Text = "";
            _partName.Text = "";
            RefreshParts();
        }

        private void RemovePart()
        {
            if (_active == null) return;
            var part = _parts.CurrentRow?.DataBoundItem as ProjectPart
                ?? throw new InvalidOperationException("外す品番を一覧から選んでください。");
            if (MessageBox.Show(this, "品番「" + part.PartNumber + "」をこの案件から外します。見積やファイルには影響しません。よろしいですか？", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            if (!_services.Db.RemoveProjectPart(part.Id))
                throw new InvalidOperationException("その品番は既に外されています。読み直してください。");
            RefreshParts();
        }

        // ---- 完了・再開 ----

        private void ShowState(SalesProject? project)
        {
            _closeOrReopen.Enabled = project != null;
            _closeOrReopen.Text = project?.IsClosed == true ? "再開する…" : "完了にする…";
            ShowPin(project);
            if (project == null)
            {
                _state.Text = "新規（保存すると進行中）";
                return;
            }

            if (!project.IsClosed)
            {
                _state.Text = "【進行中】";
                return;
            }

            var last = _services.Db.ListProjectEvents(project.Id).FirstOrDefault(e => e.IsClose);
            _state.Text = "【完了】" + (last == null ? "" : last.OutcomeText + "（" + last.At.LocalDateTime.ToString("yyyy/MM/dd") + "）");
        }

        private void CloseOrReopen()
        {
            if (_active == null) throw new InvalidOperationException("先に営業案件を保存して開いてください。");
            if (HasPendingInput) throw new InvalidOperationException("保存していない編集内容があります。先に「保存」するか、読み直してください。");
            var project = _services.Db.GetSalesProject(_active.Id) ?? throw new InvalidOperationException("営業案件が見つかりません。");
            var openChildren = _services.Db.ListChildProjects(project.Id).Count(c => !c.IsClosed);
            using (var dialog = new ProjectClosureDialog(_services, project, openChildren))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
            }

            ReloadList(project.Id);
            LoadProject(_services.Db.GetSalesProject(project.Id));
            if (_eventsPage != null) _lowerTabs.SelectedTab = _eventsPage; // 記録した履歴を見せる
            ProjectSaved?.Invoke(project.Id);
        }

        // ---- ホームに固定（DECISIONS.md 28） ----

        // 固定は表示の好みなので、保存ボタンを待たずにすぐ反映する。☆／★の記号と文字で状態を示す。
        private void ShowPin(SalesProject? project)
        {
            _pin.Enabled = project != null;
            var pinned = project != null && _services.Db.IsProjectPinned(project.Id);
            _pin.Text = pinned ? "★ ホームの固定を外す" : "☆ ホームに固定";
        }

        private void TogglePin()
        {
            if (_active == null) throw new InvalidOperationException("先に営業案件を保存して開いてください。");
            var pinned = _services.Db.IsProjectPinned(_active.Id);
            _services.Db.SetProjectPinned(_active.Id, !pinned);
            ShowPin(_active);
        }

        // ---- 目的・戦略・制約（DECISIONS.md 21） ----

        private Control BuildPolicyFields()
        {
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2, Margin = new Padding(0) };
            for (var i = 0; i < 3; i++) panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            panel.Controls.Add(Caption(ProjectPolicy.Label(ProjectPolicy.Purpose)), 0, 0);
            panel.Controls.Add(Caption(ProjectPolicy.Label(ProjectPolicy.Strategy)), 1, 0);
            panel.Controls.Add(Caption(ProjectPolicy.Label(ProjectPolicy.Constraints)), 2, 0);
            panel.Controls.Add(_purpose, 0, 1);
            panel.Controls.Add(_strategy, 1, 1);
            panel.Controls.Add(_constraints, 2, 1);
            return panel;
        }

        private TabPage BuildPolicyPage()
        {
            var page = new TabPage("方針の変更履歴") { BackColor = UiStyle.Background };
            _policy.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "日時", Width = 150 });
            _policy.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "欄", Width = 110 });
            _policy.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "変更前", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 120 });
            _policy.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "変更後", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 120 });
            _policy.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "理由", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 120 });
            _policy.SelectionChanged += (s, e) => ShowPolicyDetail();
            var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
            split.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
            split.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
            split.Controls.Add(_policy, 0, 0);
            split.Controls.Add(_policyDetail, 0, 1);
            page.Controls.Add(split);
            page.Controls.Add(new Label
            {
                Dock = DockStyle.Top,
                Height = 30,
                Text = "目的・戦略・制約を変えるたびに1件ずつ残ります（新しい順）。記録は消しません。行を選ぶと、下に全文を表示します。",
            });
            return page;
        }

        private void RefreshPolicy()
        {
            _policy.Rows.Clear();
            _policyChanges = _active == null ? new List<ProjectPolicyChange>() : _services.Db.ListPolicyChanges(_active.Id);
            foreach (var c in _policyChanges)
            {
                var row = _policy.Rows.Add(c.At.LocalDateTime.ToString("yyyy/MM/dd HH:mm"), c.FieldLabel, OneLine(c.OldText, "（空）"), OneLine(c.NewText, "（空）"),
                    OneLine(c.Reason, "（記入なし）"));
                _policy.Rows[row].Tag = c; // 見出しで並べ替えても、行から元の記録を引けるようにする
            }
            ShowPolicyDetail();
        }

        private void ShowPolicyDetail()
        {
            // 行の番号ではなく、行に持たせた記録を読む（見出しで並べ替えると、番号と一覧の順がずれるため）
            if (!(_policy.CurrentRow?.Tag is ProjectPolicyChange c))
            {
                _policyDetail.Text = _policyChanges.Count == 0 ? "まだ変更の記録はありません。" : "";
                return;
            }
            _policyDetail.Text = c.At.LocalDateTime.ToString("yyyy/MM/dd HH:mm") + "　" + c.FieldLabel
                + "\r\n\r\n【変更前】\r\n" + Lines(c.OldText, "（空）")
                + "\r\n\r\n【変更後】\r\n" + Lines(c.NewText, "（空）")
                + "\r\n\r\n【理由】\r\n" + Lines(c.Reason, "（記入なし）");
        }

        private static string Lines(string text, string empty)
            => string.IsNullOrWhiteSpace(text) ? empty : text.Replace("\r\n", "\n").Replace("\n", "\r\n");

        // 一覧の1行に収める（改行を空白に、長い文は切る）。全文は下の欄で読む。
        private static string OneLine(string text, string empty)
        {
            if (string.IsNullOrWhiteSpace(text)) return empty;
            var line = text.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Trim();
            return line.Length > 120 ? line.Substring(0, 120) + "…" : line;
        }

        private TabPage BuildEventsPage()
        {
            var page = new TabPage("完了・再開の履歴") { BackColor = UiStyle.Background };
            _events.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            _events.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "日時", Width = 150 });
            _events.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "操作", Width = 70 });
            _events.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "結果", Width = 150 });
            _events.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "理由", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 120 });
            _events.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "教訓", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 120 });
            page.Controls.Add(_events);
            page.Controls.Add(new Label
            {
                Dock = DockStyle.Top,
                Height = 30,
                Text = "完了・再開のたびに1件ずつ残ります（新しい順）。記録は消しません。完了・再開は「保存」の横のボタンで行います。",
            });
            return page;
        }

        private void RefreshEvents()
        {
            _events.Rows.Clear();
            if (_active == null) return;
            foreach (var e in _services.Db.ListProjectEvents(_active.Id))
            {
                _events.Rows.Add(e.At.LocalDateTime.ToString("yyyy/MM/dd HH:mm"), e.ActionText, e.OutcomeText, e.Reason, e.Lesson);
            }
        }

        // ---- 過去の教訓（同じ得意先・種類） ----

        private TabPage BuildLessonsPage()
        {
            var page = new TabPage("過去の教訓") { BackColor = UiStyle.Background };
            _lessons.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            _lessons.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
            _lessons.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "一致", Width = 130 });
            _lessons.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "完了日", Width = 100 });
            _lessons.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "案件", Width = 200 });
            _lessons.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "得意先", Width = 120 });
            _lessons.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "種類", Width = 100 });
            _lessons.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "結果", Width = 110 });
            _lessons.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "理由", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 120 });
            _lessons.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "教訓", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 120 });
            _lessons.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) Run(ShowLessonText); };
            page.Controls.Add(_lessons);
            page.Controls.Add(new Label
            {
                Dock = DockStyle.Top,
                Height = 30,
                Text = "この案件と同じ得意先（会社）か同じ種類の、完了した案件の理由・教訓です（一致の強い順、新しい順）。行をダブルクリックで全文。",
            });
            var actions = Actions();
            actions.Height = 56;
            actions.Controls.Add(Button("全文を見る", ShowLessonText, 140));
            actions.Controls.Add(Button("その案件を開く", OpenLessonProject, 170));
            page.Controls.Add(actions);
            return page;
        }

        // DBから読み直す。得意先・種類の欄を変えたときは、読み直さずに照合だけやり直す（ShowLessons）。
        private void RefreshLessons()
        {
            _lessonProjects = _services.Db.ListSalesProjects();
            _lessonEvents = _services.Db.ListAllProjectEvents();
            ShowLessons();
        }

        // 照合は、画面の得意先・種類の欄（保存前の値を含む）で行う。新しく作る案件でも、選んだ時点で見られる。
        private void ShowLessons()
        {
            var customer = (_customer.SelectedItem as CustomerChoice)?.Id;
            _shownLessons = ProjectLessons.Related(_active?.Id, customer, _kind.Text, _lessonProjects, _lessonEvents);
            _lessons.Rows.Clear();
            foreach (var l in _shownLessons)
            {
                var row = _lessons.Rows.Add(l.Match, l.At.LocalDateTime.ToString("yyyy/MM/dd"), l.Path, l.CustomerLabel, l.Kind, l.Outcome, l.Reason, l.Lesson);
                _lessons.Rows[row].Tag = l; // 見出しで並べ替えても、行から元の教訓を引けるようにする
            }

            if (_lessonsPage != null) _lessonsPage.Text = _shownLessons.Count > 0 ? "過去の教訓（" + _shownLessons.Count + "件）" : "過去の教訓";
        }

        private ProjectLesson SelectedLesson()
        {
            // 行の番号ではなく、行に持たせた教訓を読む（見出しで並べ替えると、番号と一覧の順がずれるため）
            return _lessons.CurrentRow?.Tag as ProjectLesson ?? throw new InvalidOperationException("一覧から教訓を選んでください。");
        }

        private void ShowLessonText()
        {
            var l = SelectedLesson();
            MessageBox.Show(this, l.Path + "（" + l.CustomerLabel + "・" + l.Kind + "）\r\n" + l.Match + "　完了日：" + l.At.LocalDateTime.ToString("yyyy/MM/dd")
                + "\r\n結果：" + l.Outcome + "\r\n\r\n理由：\r\n" + l.Reason + "\r\n\r\n教訓：\r\n" + l.Lesson,
                "過去の教訓", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void OpenLessonProject() => OpenOther(SelectedLesson().ProjectId);

        // ---- この案件の中の案件 ----

        private TabPage BuildChildrenPage()
        {
            var page = new TabPage("この案件の中の案件") { BackColor = UiStyle.Background };
            _children.Format += (s, e) =>
            {
                if (e.ListItem is SalesProject child)
                    e.Value = (child.IsClosed ? "【完了】" : "【進行中】") + child.Name + " / " + child.Kind
                        + (child.DueDate.HasValue ? " / 期限 " + child.DueDate.Value.ToString("yyyy/MM/dd") : "")
                        + (child.ChildCount > 0 ? " / 中の案件 " + child.ChildCount + "件" : "");
            };
            _children.DoubleClick += (s, e) => Run(OpenChild);
            page.Controls.Add(_children);
            var help = new Label { Dock = DockStyle.Top, Height = 30, Text = "案件を進める中で出てきた別の課題を、この案件の中に案件として置きます。得意先は、この案件と同じになります。" };
            page.Controls.Add(help);
            var actions = Actions();
            actions.Height = 56;
            actions.Controls.Add(Button("この案件の中に案件を追加…", AddChild, 260));
            actions.Controls.Add(Button("選んだ案件を開く", OpenChild, 180));
            actions.Controls.Add(Button("親の案件を開く", OpenParent, 170));
            page.Controls.Add(actions);
            return page;
        }

        private void RefreshChildren()
        {
            _children.DataSource = _active == null ? new List<SalesProject>() : new List<SalesProject>(_services.Db.ListChildProjects(_active.Id));
        }

        private void AddChild()
        {
            if (_active == null || _dirty)
                throw new InvalidOperationException("先に営業案件の内容を「保存」してください。");
            using (var dialog = new ChildProjectDialog(_services, _active))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
            }

            ReloadList(_active.Id);
            LoadProject(_services.Db.GetSalesProject(_active.Id));
            _lowerTabs.SelectedIndex = 2;
        }

        private void OpenChild()
        {
            var child = _children.SelectedItem as SalesProject
                ?? throw new InvalidOperationException("開く案件を一覧から選んでください。");
            OpenOther(child.Id);
        }

        private void OpenParent()
        {
            if (_active?.ParentId == null) throw new InvalidOperationException("この案件は、一番上の案件です（親の案件はありません）。");
            OpenOther(_active.ParentId.Value);
        }

        private void OpenOther(Guid id)
        {
            if (OpenProjectRequested != null)
            {
                OpenProjectRequested(id); // 案件画面が、保存していない入力を確かめてから切り替える
                return;
            }

            if (!ConfirmDiscard()) return;
            ReloadList(id);
            LoadProject(_services.Db.GetSalesProject(id));
        }

        // 「品番を追加」を押していない品番の入力も、保存していない入力として扱う
        private bool HasPendingInput => _dirty || _partNumber.Text.Trim().Length > 0 || _partName.Text.Trim().Length > 0;

        private bool ConfirmDiscard() => !HasPendingInput || MessageBox.Show(this, "保存していない編集内容を破棄して進みますか？", Text,
            MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

        private Button Button(string text, Action action, int width)
        {
            var button = UiStyle.CreateButton(text, false, width);
            button.Click += (s, e) => Run(action);
            return button;
        }

        private void Run(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is Microsoft.Data.Sqlite.SqliteException)
            { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
            { MessageBox.Show(this, "フォルダを作れませんでした。\r\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        // ---- 案件のフォルダ（DECISIONS.md 05、PROJECT_FOLDERS.md） ----

        private Control BuildFolderRow()
        {
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, Margin = new Padding(0) };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160));
            row.Controls.Add(_folder, 0, 0);
            _makeFolder.Click += (s, e) => Run(MakeFolder);
            _openFolder.Click += (s, e) => Run(OpenFolder);
            _addFolder.Click += (s, e) => Run(AddFolder);
            row.Controls.Add(_makeFolder, 1, 0);
            row.Controls.Add(_openFolder, 2, 0);
            row.Controls.Add(_addFolder, 3, 0);
            return row;
        }

        private void ShowFolder(SalesProject? project)
        {
            var has = project != null && project.FolderPath.Length > 0;
            _folder.Text = project == null ? "（保存すると作れます）" : has ? project.FolderPath : "未作成（「フォルダを作る…」で作ります）";
            _makeFolder.Visible = !has;
            _openFolder.Visible = has;
            _addFolder.Visible = has;
            _makeFolder.Enabled = project != null;
        }

        private void MakeFolder()
        {
            if (_active == null) throw new InvalidOperationException("先に案件を保存してください。");
            if (HasPendingInput) throw new InvalidOperationException("保存していない変更があります。先に「保存」してから、フォルダを作ってください。");
            var root = _services.WorkspaceRoot;
            var plan = _services.Db.PlanProjectFolder(_active.Id, root);
            var subs = plan.Subfolders.Count == 0 ? "（なし。種類「" + _active.Kind + "」の雛形は「種類の登録…」で登録できます）" : string.Join("、", plan.Subfolders);
            var text = (plan.AlreadyExists ? "次のフォルダは既にあります。この案件のフォルダとして使います（中のファイルは変えません）。" : "次のフォルダを作ります。")
                + "\r\n\r\n" + plan.FullPath + "\r\n\r\n中に作るフォルダ：" + subs
                + "\r\n\r\nあとで案件名を変えても、フォルダの名前は変わりません。よろしいですか？";
            if (MessageBox.Show(this, text, "フォルダを作る", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            _services.Db.CreateProjectFolder(plan, root);
            // 入力欄ごと読み直す。案件の情報だけ新しくすると、他の画面での変更（目的・期限など）が
            // 入力欄には古いまま残り、次の保存で確認なしに上書きしてしまう
            LoadProject(_services.Db.GetSalesProject(_active.Id));
        }

        private void OpenFolder()
        {
            if (_active == null || _active.FolderPath.Length == 0) throw new InvalidOperationException("この案件のフォルダはまだありません。");
            var full = ProjectFolders.FullPath(_services.WorkspaceRoot, _active.FolderPath);
            if (!System.IO.Directory.Exists(full)) throw new InvalidOperationException("フォルダが見つかりません。\r\n" + full);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + full + "\"") { UseShellExecute = true });
        }

        private void AddFolder()
        {
            if (_active == null || _active.FolderPath.Length == 0) throw new InvalidOperationException("この案件のフォルダはまだありません。");
            var name = CostPrompt.Show(this, "フォルダを足す", "案件のフォルダの中に作るフォルダの名前", "", "作る", "名前を入力してください。");
            if (name == null) return;
            var made = _services.Db.AddProjectSubfolder(_active.Id, _services.WorkspaceRoot, name);
            MessageBox.Show(this, "フォルダを作りました。\r\n" + made, "フォルダを足す", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private static FlowLayoutPanel Actions() => new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 96, AutoScroll = true };
        private static Label Caption(string text) => new Label { Text = text, Dock = DockStyle.Fill };

        private sealed class CustomerChoice
        {
            public CustomerChoice(long? id, string name) { Id = id; Name = name; }
            public long? Id { get; }
            public string Name { get; }
        }

        private sealed class QuoteChoice
        {
            public AnkenRecord Record { get; }
            public string Label => Record.ClientName + " / " + Record.RequestDate.ToString("yyyyMMdd") + " / " + Record.PartNumber + " / " + Record.Note;
            public QuoteChoice(AnkenRecord record) { Record = record; }
        }
    }
}
