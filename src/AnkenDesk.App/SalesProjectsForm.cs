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
        private readonly CheckBox _closed = new CheckBox { Text = "完了（外せば再開。子の見積状態は変更しない）", AutoSize = true };
        private readonly Label _current = new Label { Dock = DockStyle.Fill };
        private readonly DataGridView _quotes = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
            AllowUserToDeleteRows = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoGenerateColumns = false, RowHeadersVisible = false };
        private readonly ComboBox _unassigned = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = "Label" };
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
        {
            _services = services;
            UiStyle.Apply(this);
            Text = "営業案件（親）";
            ClientSize = new Size(1000, 760);
            _projects.FormattingEnabled = true;
            _projects.Format += (s, e) =>
            {
                if (e.ListItem is SalesProject project)
                    e.Value = (project.IsClosed ? "【完了】" : "【進行中】") + project.Name + " / " + project.Kind + " / " + project.QuoteCount + "件";
            };
            // 種類は登録制（schema 12）。DBの一覧を候補に出す。一覧に無い種類も入力できる（従来どおり）。
            _kind.Items.AddRange(_services.Db.ListProjectKinds().Cast<object>().ToArray());
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 4 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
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
                var project = _projects.SelectedItem as SalesProject;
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

            var editor = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 5 };
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 75));
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            editor.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            editor.Controls.Add(Caption("案件名"), 0, 0); editor.Controls.Add(_name, 1, 0);
            editor.Controls.Add(Caption("種別"), 0, 1); editor.Controls.Add(_kind, 1, 1);
            editor.Controls.Add(Caption("目的・メモ"), 0, 2); editor.Controls.Add(_purpose, 1, 2);
            editor.Controls.Add(_closed, 1, 3);
            var save = UiStyle.CreateButton("保存", true, 120);
            save.Click += (s, e) => Run(SaveProject);
            editor.Controls.Add(save, 1, 4);
            upper.Controls.Add(editor, 1, 0);
            root.Controls.Add(upper, 0, 1);
            root.Controls.Add(_current, 0, 2);

            var lower = new Panel { Dock = DockStyle.Fill };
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
            quoteActions.Controls.Add(Button("品番を登録", RegisterQuote, 140));
            quoteActions.Controls.Add(Button("見積を開く", OpenQuote, 140));
            quoteActions.Controls.Add(Button("関連を解除", UnlinkSelected, 140));
            quoteActions.Controls.Add(Button("読み直す", () => { if (ConfirmDiscard()) { ReloadList(_active?.Id); LoadProject(_active == null ? null : _services.Db.GetSalesProject(_active.Id)); } }, 140));
            lower.Controls.Add(quoteActions);
            root.Controls.Add(lower, 0, 3);
            Controls.Add(root);
            _name.TextChanged += (s, e) => { if (!_loading) _dirty = true; };
            _kind.TextChanged += (s, e) => { if (!_loading) _dirty = true; };
            _purpose.TextChanged += (s, e) => { if (!_loading) _dirty = true; };
            _closed.CheckedChanged += (s, e) => { if (!_loading) _dirty = true; };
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

        void IProjectScopedView.LockProject()
        {
            // 1案件表示では一覧を出していないので、ここで止めるものはない
        }

        bool IProjectScopedView.ConfirmLeave() => ConfirmDiscard();

        void IProjectScopedView.RefreshView()
        {
            if (!_dirty) LoadProject(_active == null ? null : _services.Db.GetSalesProject(_active.Id));
            else RefreshQuotes();
        }

        private void SaveProject()
        {
            if (_active == null)
                _active = _services.Db.AddSalesProject(_name.Text, _kind.Text, _purpose.Text, DateTimeOffset.Now);
            else
            {
                _services.Db.UpdateSalesProject(_active.Id, _active.Revision, _name.Text, _kind.Text, _purpose.Text, _closed.Checked, DateTimeOffset.Now);
                _active = _services.Db.GetSalesProject(_active.Id);
            }
            ReloadList(_active!.Id);
            LoadProject(_active);
            ProjectSaved?.Invoke(_active.Id);
        }

        private void ReloadList(Guid? selected)
        {
            var projects = new List<SalesProject>(_services.Db.ListSalesProjects());
            _projects.DataSource = projects;
            if (selected.HasValue) _projects.SelectedItem = projects.FirstOrDefault(p => p.Id == selected.Value);
        }

        private void LoadProject(SalesProject? project)
        {
            _loading = true;
            _active = project;
            _name.Text = project?.Name ?? "";
            _kind.Text = project?.Kind ?? "";
            _purpose.Text = project?.Purpose ?? "";
            _closed.Checked = project?.IsClosed ?? false;
            _closed.Enabled = project != null;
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
                "表示中：" + _active.Name + (_active.IsClosed ? "　【完了】" : "　【進行中】") + "　関連する品番別見積：" + _quotes.Rows.Count + "件";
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

        private void RegisterQuote()
        {
            if (_active == null || _dirty)
                throw new InvalidOperationException("先に営業案件の内容を「保存」してください。");
            var project = _services.Db.GetSalesProject(_active.Id);
            if (project == null || project.IsClosed)
                throw new InvalidOperationException("指定の営業案件が見つからないか、完了済みです。営業案件を確認してください。");

            using (var register = new RegisterForm(_services, parentProject: project))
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
            if (_dirty) LoadProject(_active == null ? null : _services.Db.GetSalesProject(_active.Id));
            _services.NavigateToAnken?.Invoke(quote.Id);
        }

        private AnkenRecord SelectedQuote() => _quotes.CurrentRow?.DataBoundItem as AnkenRecord
            ?? throw new InvalidOperationException("関連する品番別見積を一覧から選んでください。");

        private bool ConfirmDiscard() => !_dirty || MessageBox.Show(this, "保存していない編集内容を破棄して進みますか？", Text,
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
        }

        private static FlowLayoutPanel Actions() => new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 96, AutoScroll = true };
        private static Label Caption(string text) => new Label { Text = text, Dock = DockStyle.Fill };

        private sealed class QuoteChoice
        {
            public AnkenRecord Record { get; }
            public string Label => Record.ClientName + " / " + Record.RequestDate.ToString("yyyyMMdd") + " / " + Record.PartNumber + " / " + Record.Note;
            public QuoteChoice(AnkenRecord record) { Record = record; }
        }
    }
}
