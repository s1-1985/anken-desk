using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    internal sealed class ProjectConsultationForm : Form, IProjectScopedView
    {
        private readonly AppServices _services;
        private readonly ComboBox _project = new ComboBox { Width = 320, DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = "Name" };
        private readonly CheckedListBox _quotes = List();
        private readonly CheckedListBox _memories = List();
        private readonly CheckedListBox _documents = List();
        private readonly CheckedListBox _knowledge = List(); // 共通知識（DECISIONS 27、KNOWLEDGE_LIBRARY.md）
        private readonly CheckBox _purpose = new CheckBox { Text = "案件の目的・メモも含める", AutoSize = true };
        private readonly CheckBox _strategy = new CheckBox { Text = "戦略・方針も含める", AutoSize = true };
        private readonly CheckBox _constraints = new CheckBox { Text = "制約・前提も含める", AutoSize = true };
        private readonly CheckBox _lessons = new CheckBox { Text = "同じ得意先の過去の教訓も含める（新しい" + ProjectLessons.ConsultationMax + "件まで）", AutoSize = true };
        private readonly Label _status = new Label { Dock = DockStyle.Fill };
        private readonly Button _relatedMemory;
        private IReadOnlyList<MemorySearchHit> _relatedMemories = Array.Empty<MemorySearchHit>();
        private ProjectProgress? _loaded;
        private string _workspace = "";

        public ProjectConsultationForm(AppServices services, Guid? projectId = null)
        {
            _services = services; UiStyle.Apply(this); Text = "案件別の相談準備"; ClientSize = new Size(1120, 720);
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 5 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 85));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
            root.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "相談に使う範囲を自分で選ぶ。最初はすべて未選択。自動AI接続は無効。\r\n品番は全調達先の進捗、記憶は本文・根拠メモと根拠資料の情報、資料は名前・日付・ID等のみ、共通知識は選んだ版の本文を含める。\r\n資料本文・価格・数量・メール本文は自動取得しない。次の画面で相談内容を入力し、コピー対象の全文と外部へ渡せる内容かを確認する。" }, 0, 0);
            var selection = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true };
            selection.Controls.Add(_project); selection.Controls.Add(_purpose);
            selection.Controls.Add(_strategy); selection.Controls.Add(_constraints); selection.Controls.Add(_lessons);
            selection.Controls.Add(Button("読み直す・選択解除", Reload, 180));
            root.Controls.Add(selection, 0, 1);
            var columns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4 };
            for (var i = 0; i < 4; i++) columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            columns.Controls.Add(Group("品番の進捗（最大50件・全調達先を含む）", _quotes), 0, 0);
            columns.Controls.Add(Group("記憶（最大5件・本文と根拠情報）", _memories), 1, 0);
            columns.Controls.Add(Group("資料（最大20件・本文なし）", _documents), 2, 0);
            columns.Controls.Add(Group("共通知識（最大" + KnowledgeEntry.ConsultationMax + "件・廃止を除く）", _knowledge), 3, 0);
            root.Controls.Add(columns, 0, 2);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill };
            actions.Controls.Add(Button("選択した範囲で手動相談へ", Prepare, 250));
            _relatedMemory = Button("", PickRelatedMemory, 220);
            UpdateRelatedMemoryButton();
            actions.Controls.Add(_relatedMemory);
            actions.Controls.Add(Button("案件の相談履歴", () =>
            {
                var id = _loaded?.Project.Id ?? throw new InvalidOperationException("先に案件を読み込んでください。");
                _services.NavigateToConsultationHistory?.Invoke(id);
            }, 160));
            root.Controls.Add(actions, 0, 3); root.Controls.Add(_status, 0, 4); Controls.Add(root);
            _project.DataSource = services.Db.ListSalesProjects().ToList();
            if (projectId.HasValue) _project.SelectedItem = _project.Items.Cast<SalesProject>().FirstOrDefault(p => p.Id == projectId.Value);
            _project.SelectionChangeCommitted += (s, e) => Run(Reload);
            Run(Reload);
        }

        void IProjectScopedView.LockProject() { _project.Enabled = false; _project.Visible = false; } // 案件は案件画面の上の欄で選ぶ

        bool IProjectScopedView.ConfirmLeave() => true; // 選んだ範囲は保存しない画面なので、確認は要らない

        void IProjectScopedView.RefreshView()
        {
            // 本人が選んだ範囲を消さないよう、自動では読み直さない（「読み直す」で更新する）
        }

        private LocalDocumentStore Store(string workspace)
        {
            if (!Directory.Exists(workspace)) throw new DirectoryNotFoundException("設定された保存ルートがありません。");
            return new LocalDocumentStore(Path.Combine(workspace, "_案件デスク資料"));
        }
        private void Reload()
        {
            _relatedMemories = Array.Empty<MemorySearchHit>();
            UpdateRelatedMemoryButton();
            _loaded = null; _quotes.Items.Clear(); _memories.Items.Clear(); _documents.Items.Clear(); _knowledge.Items.Clear(); _purpose.Checked = false; _strategy.Checked = false; _constraints.Checked = false; _lessons.Checked = false;
            _status.Text = "未読込。案件を選んで読み直してください。";
            var selected = _project.SelectedItem as SalesProject ?? throw new InvalidOperationException("営業案件を選んでください。");
            var workspace = _services.WorkspaceRoot;
            var progress = _services.Db.ListProjectProgress(DateTime.Today).SingleOrDefault(p => p.Project.Id == selected.Id)
                ?? throw new InvalidOperationException("営業案件がありません。画面を開き直してください。");
            var store = Store(workspace);
            var memories = store.ListProjectMemory(selected.Id);
            var assignments = store.ListAssignments().Where(a => a.ProjectId == selected.Id.ToString("N")).ToList();
            var receipts = store.ListReceipts().ToDictionary(r => r.Id);
            if (assignments.Any(a => !receipts.ContainsKey(a.ReceiptId)))
                throw new InvalidDataException("関連する資料の受領記録が見つかりません。保管庫を確認してください。");
            var knowledge = _services.Db.ListKnowledge(null, null, false, DateTime.Today);
            // 全部読み取れた後に画面へ出す。失敗時に前案件の選択を残さない。
            foreach (var q in progress.Quotes)
                _quotes.Items.Add(new Choice<long>(q.Anken.Id, q.Anken.ClientName + " / " + q.Anken.PartNumber + " / " + q.Total + "社 / " + q.Anken.Status));
            foreach (var m in memories)
                _memories.Items.Add(new Choice<ProjectMemoryEntry>(m, m.Kind + " / " + m.EffectiveState(DateTimeOffset.Now) + " / " + m.Title + " / v" + m.Revision));
            foreach (var a in assignments)
                _documents.Items.Add(new Choice<DocumentAssignment>(a, a.Category + " / " + receipts[a.ReceiptId].OriginalName));
            foreach (var k in knowledge)
            {
                var state = k.ExpiryLabel(DateTime.Today);
                _knowledge.Items.Add(new Choice<KnowledgeEntry>(k, k.Category + " / " + k.Title + (state.Length == 0 ? "" : " / " + state) + " / v" + k.Revision));
            }
            _loaded = progress; _workspace = workspace;
            _status.Text = progress.Project.Name + " / 読込日時: " + DateTimeOffset.Now.ToString("yyyy/MM/dd HH:mm:ss")
                + "\r\n未選択情報は相談文に含めない。32000文字超過時は切り捨てず、選択の削減を求める。";
        }

        private ProjectProgress RequireLoadedProject()
        {
            var loaded = _loaded ?? throw new InvalidOperationException("先に案件を読み込んでください。");
            if ((_project.SelectedItem as SalesProject)?.Id != loaded.Project.Id
                || !string.Equals(_workspace, _services.WorkspaceRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("案件または保存先が変更されています。読み直してください。");
            return loaded;
        }

        private void UpdateRelatedMemoryButton()
            => _relatedMemory.Text = "別案件の記憶…（" + _relatedMemories.Count + "件）";

        private void PickRelatedMemory()
        {
            var loaded = RequireLoadedProject();
            var projects = _services.Db.ListSalesProjects();
            var target = projects.SingleOrDefault(p => p.Id == loaded.Project.Id);
            if (target == null || target.Revision != loaded.Project.Revision)
                throw new InvalidOperationException("案件情報が変更されています。読み直して選び直してください。");
            if (!target.CustomerId.HasValue)
                throw new InvalidOperationException("別案件の記憶を探すには、この案件の得意先を設定してください。");
            var workspace = _workspace;
            using (var dialog = new ConsultationMemoryDialog(projects.ToDictionary(p => p.Id, p => p.Name),
                query => Store(workspace).SearchConsultationMemory(target, projects, query, DateTime.Today), _relatedMemories))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                _relatedMemories = dialog.SelectedMemories;
                UpdateRelatedMemoryButton();
            }
        }

        private void Prepare()
        {
            var loaded = RequireLoadedProject();
            var quoteIds = _quotes.CheckedItems.Cast<Choice<long>>().Select(c => c.Value).ToArray();
            var memoryVersions = _memories.CheckedItems.Cast<Choice<ProjectMemoryEntry>>().ToDictionary(c => c.Value.Id, c => c.Value.Revision);
            var assignments = _documents.CheckedItems.Cast<Choice<DocumentAssignment>>().ToDictionary(c => c.Value.ReceiptId, c => c.Value.Id);
            var includePurpose = _purpose.Checked;
            var includeStrategy = _strategy.Checked;
            var includeConstraints = _constraints.Checked;
            var includeLessons = _lessons.Checked;
            var knowledgeVersions = _knowledge.CheckedItems.Cast<Choice<KnowledgeEntry>>().ToDictionary(c => c.Value.Id, c => c.Value.Revision);
            var relatedMemories = _relatedMemories;
            var workspace = _workspace;
            var context = Background.Run(this, "選択した範囲と根拠の整合性を確認しています。", () =>
            {
                var latest = _services.Db.ListProjectProgress(DateTime.Today).SingleOrDefault(p => p.Project.Id == loaded.Project.Id);
                if (latest == null || latest.Project.Revision != loaded.Project.Revision)
                    throw new InvalidOperationException("案件情報が変更されています。読み直して選び直してください。");
                var projects = includeLessons || relatedMemories.Count > 0 ? _services.Db.ListSalesProjects() : Array.Empty<SalesProject>();
                var lessons = includeLessons
                    ? ProjectLessons.ForConsultation(latest.Project, projects, _services.Db.ListAllProjectEvents())
                    : null;
                var knowledge = knowledgeVersions.Count == 0 ? null : _services.Db.KnowledgeForConsultation(knowledgeVersions);
                return Store(workspace).BuildProjectConsultationContext(latest, quoteIds, memoryVersions, assignments,
                    includePurpose, includeStrategy, includeConstraints, lessons, knowledge, DateTimeOffset.Now, relatedMemories, projects);
            });
            using (var dialog = new ManualAiForm(_services.Db, context, (exchange, response, at) =>
            {
                if (!string.Equals(workspace, _services.WorkspaceRoot, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("保存ルートが変更されています。元の保存先を確認してください。");
                var target = _services.Db.GetSalesProject(loaded.Project.Id) ?? throw new InvalidOperationException("保存先案件がありません。");
                return Store(workspace).SaveProjectConsultation(target, exchange, response, true, at);
            }, loaded.Project.Name + " / " + loaded.Project.Id.ToString("N"))) dialog.ShowDialog(this);
        }
        private void Run(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is IOException
                || ex is UnauthorizedAccessException || ex is SerializationException || ex is Microsoft.Data.Sqlite.SqliteException)
            { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
        private Button Button(string text, Action action, int width)
        { var b = UiStyle.CreateButton(text, false, width); b.Click += (s, e) => Run(action); return b; }
        private static CheckedListBox List() => new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, HorizontalScrollbar = true };
        private static GroupBox Group(string title, Control list)
        { var group = new GroupBox { Text = title, Dock = DockStyle.Fill, Padding = new Padding(8) }; group.Controls.Add(list); return group; }
        private sealed class Choice<T>
        {
            public T Value { get; }
            private readonly string _label;
            public Choice(T value, string label) { Value = value; _label = label; }
            public override string ToString() => _label;
        }
    }
}
