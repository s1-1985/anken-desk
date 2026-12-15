using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;
using AnkenDesk.OutlookAccess;

namespace AnkenDesk.App
{
    internal sealed class MailTrackingForm : Form, IProjectScopedView
    {
        private readonly AppServices _services;
        private readonly ComboBox _project = new ComboBox { Width = 280, DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = "Name" };
        private readonly DateTimePicker _since = new DateTimePicker { Width = 140, Value = DateTime.Today.AddDays(-30), Format = DateTimePickerFormat.Short };
        private readonly NumericUpDown _limit = new NumericUpDown { Minimum = 1, Maximum = 100000, Value = 5000, Width = 90 };
        private readonly CheckBox _automatic = new CheckBox { Text = "この画面の表示中、5分ごとに追跡", AutoSize = true };
        private readonly TextBox _status = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical };
        private readonly DataGridView _grid = new DataGridView { Dock = DockStyle.Fill, AutoGenerateColumns = false, ReadOnly = true,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, MultiSelect = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, RowHeadersVisible = false };
        private readonly DataGridView _candidates = new DataGridView { Dock = DockStyle.Fill, AutoGenerateColumns = false, ReadOnly = true,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, MultiSelect = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, RowHeadersVisible = false };
        private readonly CheckBox _showDecided = new CheckBox { Text = "外した・追加済みの候補も表示", AutoSize = true, Margin = new Padding(12, 12, 3, 3) };
        private readonly Label _candidateTitle = new Label { AutoSize = true, Margin = new Padding(3, 12, 12, 3) };
        private readonly Timer _timer = new Timer { Interval = 300000 };
        private bool _busy;
        private Guid? _scope;

        /// <param name="projectId">案件画面の中で開くときの営業案件。一覧をその案件の追跡だけにする。</param>
        public MailTrackingForm(AppServices services, Guid? projectId = null)
        {
            _services = services; UiStyle.Apply(this); Text = "営業案件のメール追跡"; ClientSize = new Size(1080, 740);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 6, ColumnCount = 1, Padding = new Padding(16) };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 80)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // ボタンの行は折り返しに合わせた高さ
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 45)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 55)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 120));
            layout.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "Outlookで選んだメールの会話を営業案件へ登録する。登録したストアの既定の受信トレイ・送信済みアイテムが対象。\r\nMSG・検索用本文・通常添付をローカルへ保存する。移動済みメール・独自フォルダは対象外。回答状態は変更しない。" }, 0, 0);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            actions.Controls.Add(_project); actions.Controls.Add(new Label { Text = "開始日", AutoSize = true }); actions.Controls.Add(_since);
            actions.Controls.Add(Button("選択メールを起点登録", Register, 230));
            actions.SetFlowBreak(actions.Controls[actions.Controls.Count - 1], true);
            actions.Controls.Add(Button("今すぐ追跡", Synchronize, 140)); actions.Controls.Add(_automatic);
            actions.Controls.Add(new Label { Text = "各フォルダの上限", AutoSize = true }); actions.Controls.Add(_limit);
            actions.Controls.Add(Button("停止 / 再開", Toggle, 130)); actions.Controls.Add(Button("開始日を変更・再取得", Reset, 220));
            // 返信（DECISIONS 08。MAIL_REPLY.md）。下書きをOutlookで開くだけで、送らない。
            actions.Controls.Add(Button("返信を作る", () => OpenReply(false), 140)); actions.Controls.Add(Button("全員に返信を作る", () => OpenReply(true), 190));
            layout.Controls.Add(actions, 0, 1);
            foreach (var column in new[] { new[] { "Project", "営業案件" }, new[] { "Subject", "起点メールの件名" }, new[] { "Since", "開始日時" }, new[] { "State", "状態" } })
                _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = column[0], HeaderText = column[1], AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            layout.Controls.Add(_grid, 0, 2);
            // 別の会話の候補（DECISIONS.md 04）：件名・品番が合う別の会話。承認したものだけ追跡に加える
            var candidateBar = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true };
            candidateBar.Controls.Add(_candidateTitle);
            candidateBar.Controls.Add(Button("追跡に加える…", AcceptCandidate, 170));
            candidateBar.Controls.Add(Button("候補から外す", RejectCandidate, 150));
            candidateBar.Controls.Add(Button("候補に戻す", RestoreCandidate, 130));
            candidateBar.Controls.Add(_showDecided);
            _candidateTitle.Font = new Font(Font, FontStyle.Bold);
            layout.Controls.Add(candidateBar, 0, 3);
            foreach (var column in new[] { new[] { "Project", "営業案件", "120" }, new[] { "Subject", "件名（最新のメール）", "260" }, new[] { "Sender", "差出人", "150" },
                new[] { "Received", "日時", "110" }, new[] { "Reasons", "候補にした理由", "220" }, new[] { "State", "状態", "110" } })
                _candidates.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = column[0], HeaderText = column[1], AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = int.Parse(column[2]) });
            layout.Controls.Add(_candidates, 0, 4);
            layout.Controls.Add(_status, 0, 5); Controls.Add(layout);
            _showDecided.CheckedChanged += (s, e) => Run(Reload);
            _project.DataSource = _services.Db.ListSalesProjects().ToList();
            _scope = projectId;
            if (projectId.HasValue) _project.SelectedItem = _project.Items.Cast<SalesProject>().FirstOrDefault(p => p.Id == projectId.Value);
            Reload();
            _automatic.CheckedChanged += (s, e) => { if (_automatic.Checked) _timer.Start(); else _timer.Stop(); };
            _timer.Tick += (s, e) => { if (Visible && !_busy && !MailSyncGate.IsBusy) Run(Synchronize); };
            FormClosed += (s, e) => _timer.Dispose();
        }
        private void Register()
        {
            var project = _project.SelectedItem as SalesProject ?? throw new InvalidOperationException("営業案件を選んでください。");
            var mail = Background.Run(this, "Outlookの選択メールを確認しています。", () =>
            { using (var inbox = new OutlookInbox()) return inbox.GetSelected(1).FirstOrDefault(); })
                ?? throw new InvalidOperationException("Outlookで起点にするメールを1通選んでください。");
            if (MessageBox.Show(this, "「" + mail.Subject + "」の会話を「" + project.Name + "」へ関連付け、追跡対象にしますか？", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            _services.Db.AddMailWatch(project.Id, mail, new DateTimeOffset(_since.Value.Date)); Reload();
            _status.Text = "起点を登録した。「今すぐ追跡」で指定日以降を取得する。既に登録済みの場合は開始日と取得位置を維持する。";
        }
        private void Synchronize()
        {
            if (_busy) return;
            if (!Directory.Exists(_services.WorkspaceRoot)) throw new DirectoryNotFoundException("設定された保存ルートが見つかりません。");
            var root = Path.Combine(_services.WorkspaceRoot, "_案件デスク資料"); var limit = (int)_limit.Value;
            if (!MailSyncGate.TryEnter()) throw new InvalidOperationException("起動時のメール追跡を実行中です。終わってから、もう一度押してください。");
            _busy = true;
            try
            {
                var result = Background.Run(this, "登録済みの会話と添付を保存しています。", () =>
                {
                    using (var source = new OutlookInbox()) return MailTrackingEngine.Sync(_services.Db, new LocalDocumentStore(root), source,
                        Path.Combine(AppServices.DataDir(), "mail-staging"), DateTimeOffset.Now, limit);
                });
                _status.Text = DateTime.Now.ToString("g") + " 取得 " + result.Imported + " / 保存済み " + result.AlreadySaved
                    + " / Message-IDなし " + result.WeakIdentity + " / 新しい候補 " + result.NewCandidates + "\r\n"
                    + (result.Errors.Count == 0 ? "取得範囲を確認した。資料・未分類で「未分類のみ」を外すと保存内容を確認できる。" : string.Join("\r\n", result.Errors));
            }
            finally { _busy = false; MailSyncGate.Exit(); }
            Reload();
        }

        private CandidateRow SelectedCandidate() => _candidates.CurrentRow?.DataBoundItem as CandidateRow ?? throw new InvalidOperationException("候補の会話を選んでください。");

        private void AcceptCandidate()
        {
            var row = SelectedCandidate();
            if (MessageBox.Show(this, "次の会話を「" + row.Project + "」の追跡に加えますか？\r\n\r\n件名：" + row.Candidate.Subject + "\r\n差出人：" + row.Candidate.Sender
                + "\r\n理由：" + row.Reasons + "\r\n\r\n開始日は「" + row.Candidate.Since.ToLocalTime().ToString("d") + "」です。次の「今すぐ追跡」でメールを保存します。", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            _services.Db.AcceptMailCandidate(row.Candidate.ProjectId, row.Candidate.StoreId, row.Candidate.ConversationId, DateTimeOffset.Now);
            Reload();
            _status.Text = "追跡に加えた。「今すぐ追跡」で、この会話のメールを保存する。";
        }

        private void RejectCandidate()
        {
            var row = SelectedCandidate();
            _services.Db.RejectMailCandidate(row.Candidate.ProjectId, row.Candidate.StoreId, row.Candidate.ConversationId, DateTimeOffset.Now);
            Reload();
            _status.Text = "候補から外した。この案件では、この会話を候補に出さない（「外した・追加済みの候補も表示」→「候補に戻す」で戻せる）。";
        }

        private void RestoreCandidate()
        {
            var row = SelectedCandidate();
            _services.Db.RestoreMailCandidate(row.Candidate.ProjectId, row.Candidate.StoreId, row.Candidate.ConversationId);
            Reload();
            _status.Text = "候補に戻した。";
        }
        private void OpenReply(bool replyAll)
        {
            var row = Selected();
            var opened = Background.Run(this, "Outlookで返信の下書きを作っています。", () =>
            { using (var inbox = new OutlookInbox()) return inbox.OpenReply(row.Watch, replyAll); });
            _status.Text = opened == null
                ? "この会話で相手から届いたメールが、受信トレイ（開始日以降、新しい順に" + OutlookInbox.ReplyScanLimit + "通まで）に見つからなかった。Outlookで直接返信してください。"
                : "「" + opened.Subject + "」（" + opened.ReceivedAt.ToString("g") + " 受信）への" + (replyAll ? "全員への" : "") + "返信の下書きをOutlookで開いた。送信はOutlookで行う。\r\n送ったメールは送信済みアイテムに入り、次の追跡でこの会話として保存される。";
        }
        private WatchRow Selected() => _grid.CurrentRow?.DataBoundItem as WatchRow ?? throw new InvalidOperationException("追跡する会話を選んでください。");
        private void Toggle() { var row = Selected(); _services.Db.SetMailWatchEnabled(row.Watch.Id, !row.Watch.Enabled); Reload(); }
        private void Reset()
        {
            var row = Selected();
            if (MessageBox.Show(this, "選択した会話の取得位置を解除し、開始日を「" + _since.Value.Date.ToShortDateString() + "」へ変更しますか？保存済み資料は維持する。", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            _services.Db.ResetMailWatchSince(row.Watch.Id, new DateTimeOffset(_since.Value.Date)); Reload();
        }
        void IProjectScopedView.LockProject() { _project.Enabled = false; _project.Visible = false; } // 案件は案件画面の上の欄で選ぶ

        bool IProjectScopedView.ConfirmLeave() => true;

        void IProjectScopedView.RefreshView() => Run(Reload);

        private void Reload()
        {
            var names = _services.Db.ListSalesProjects().ToDictionary(p => p.Id, p => p.Name);
            // 案件画面の中では、その案件の追跡だけを表示する（「今すぐ追跡」は従来どおり登録済みの全会話が対象）
            _grid.DataSource = _services.Db.ListMailWatches().Where(w => !_scope.HasValue || w.ProjectId == _scope.Value).Select(w => new WatchRow(w, names.TryGetValue(w.ProjectId, out var name) ? name : "案件情報なし")).ToList();
            var candidates = _services.Db.ListMailCandidates(_scope, _showDecided.Checked);
            _candidates.DataSource = candidates.Select(c => new CandidateRow(c, names.TryGetValue(c.ProjectId, out var name) ? name : "案件情報なし")).ToList();
            var pending = _showDecided.Checked ? candidates.Count(c => c.State == MailThreadCandidate.Pending) : candidates.Count;
            _candidateTitle.Text = "別の会話の候補：未確認 " + pending + "件";
        }
        private Button Button(string text, Action action, int width)
        { var button = UiStyle.CreateButton(text, false, width); button.Click += (s, e) => Run(action); return button; }
        private void Run(Action action)
        { try { action(); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException || ex is Microsoft.Data.Sqlite.SqliteException || ex is FormatException) { _status.Text = ex.Message; } }
        private sealed class CandidateRow
        {
            public MailThreadCandidate Candidate { get; }
            public string Project { get; }
            public string Subject => Candidate.Subject;
            public string Sender => Candidate.Sender;
            public string Received => Candidate.LastReceivedAt.ToLocalTime().ToString("g");
            public string Reasons => string.Join("／", Candidate.Reasons);
            public string State => MailThreadCandidate.StateLabel(Candidate.State);
            public CandidateRow(MailThreadCandidate candidate, string project) { Candidate = candidate; Project = project; }
        }

        private sealed class WatchRow
        {
            public MailWatch Watch { get; }
            public string Project { get; }
            public string Subject => Watch.AnchorSubject;
            public string Since => Watch.Since.ToLocalTime().ToString("g");
            public string State => Watch.Enabled ? "追跡中" : "停止中";
            public WatchRow(MailWatch watch, string project) { Watch = watch; Project = project; }
        }
    }
}
