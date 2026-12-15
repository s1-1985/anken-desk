using System;
using System.IO;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>
    /// ホーム（要対応）。起動時に開く画面（HANDOFF.md §5.1）。
    /// 回答待ちの案件を回答期限の近い順に並べ、期限の件数を出す。常駐はしない。
    /// </summary>
    internal sealed class MainForm : Form
    {
        private static readonly Color NavSelected = ColorTranslator.FromHtml("#DDE9EE");

        private readonly AppServices _services;
        private readonly TextBox _search = new TextBox();
        private readonly Label _subtitle = new Label();
        private readonly Label _tileOverdue = new Label();
        private readonly Label _tileToday = new Label();
        private readonly Label _tileSoon = new Label();
        private readonly Label _tileWaiting = new Label();
        // 期限が過ぎた・近い営業案件の知らせ（該当が無いときは隠す）
        private readonly Panel _projectDue = new Panel();
        private readonly Label _projectDueText = new Label();
        private RowStyle? _projectDueRow;
        private IReadOnlyList<ProjectDeadline> _deadlines = new List<ProjectDeadline>();
        private IReadOnlyList<ProjectQuestion> _overdueQuestions = new List<ProjectQuestion>();
        private Button? _deadlinesButton;
        private Button? _questionsButton;
        // ホームに固定した営業案件（固定が無いときは隠す）と、未分類の資料の件数（DECISIONS.md 28）
        private readonly Panel _pinned = new Panel();
        private readonly FlowLayoutPanel _pinnedButtons = new FlowLayoutPanel();
        private RowStyle? _pinnedRow;
        private Button? _homeDocuments;
        private readonly ToolTip _pinnedTips = new ToolTip();
        // 新着のメール（追跡で保存した、まだ見ていないメール。案件ごと。無いときは隠す。HOME_NEW_MAIL.md）
        private readonly Panel _newMail = new Panel();
        private readonly FlowLayoutPanel _newMailButtons = new FlowLayoutPanel();
        private RowStyle? _newMailRow;
        // データ一式の控えの催促（期限が来たときだけ出す。BACKUP_REMINDER.md）
        private readonly Panel _backupReminder = new Panel();
        private readonly Label _backupReminderText = new Label();
        private RowStyle? _backupReminderRow;
        private Button? _navBackup;
        private string? _autoBackupError; // 起動時の自動の控えが失敗したときの理由（次に成功するまで帯に出す）
        private readonly Button _tabNeeds = new Button();
        private readonly Button _tabAll = new Button();
        private readonly Button _tabAnswered = new Button();
        private readonly Button _tabWeek = new Button();
        private readonly Button _tabClosed = new Button();
        private readonly Button _tabExpiring = new Button();
        private Button? _navRemind;
        private Button? _navHome;
        private Button? _navSalesProjects;
        private Button? _navList;
        private Button? _navMailImport;
        private Button? _navDocuments;
        private Button? _navTodo;
        private Button? _navCostCompare;
        private Button? _navCostMultiLot;
        private Button? _navCostBatch;
        private Control? _current;
        private Button? _currentNav;
        private bool _closingEmbedded;
        private Guid? _returnProgressProjectId;
        private readonly List<Form> _embedded = new List<Form>();
        private readonly Stack<Tuple<Control, Button?>> _returnStack = new Stack<Tuple<Control, Button?>>();
        private readonly Panel _body = new Panel { Dock = DockStyle.Fill };
        private Control? _homeView;
        private AnkenListView? _listView;
        private readonly List<Button> _viewNavs = new List<Button>();
        private readonly HoverPreview _hover = new HoverPreview();
        private readonly System.Windows.Forms.Timer _hoverTimer = new System.Windows.Forms.Timer { Interval = 600 };
        private int _hoverRow = -1;
        private readonly DataGridView _grid = new DataGridView();
        private readonly Label _empty = new Label();
        private readonly Label _workspace = new Label();
        private readonly Label _mailNotice = new Label(); // 起動時のメール追跡の結果（DECISIONS.md 24の一部）
        private System.Collections.Generic.IReadOnlyList<string> _mailNoticeErrors = new string[0];
        private readonly System.Windows.Forms.Timer _mailTimer = new System.Windows.Forms.Timer { Interval = 60000 }; // 定期のメール追跡の判定（1分ごと。MAIL_PERIODIC_TRACKING.md）
        private DateTimeOffset _lastMailRun = DateTimeOffset.Now; // 前回、起動時/定期の追跡を始めた時刻（まだなら起動した時刻）
        private NotifyIcon? _tray; // 閉じるボタンでしまったときのトレイのアイコン（TRAY_RESIDENT.md）
        private bool _exitRequested; // トレイの「終了」を選んだ
        private bool _trayNoticeShown; // トレイにしまった案内は、起動ごとに一度だけ
        private System.Threading.EventWaitHandle? _showRequest; // 2つ目の起動から「前に出して」を受け取る
        private System.Threading.RegisteredWaitHandle? _showRequestWait;

        private HomeFilter _filter = HomeFilter.NeedsAction;
        private IReadOnlyList<HomeRow> _allRows = new List<HomeRow>();
        private HierarchyLabels? _labels;

        public MainForm(AppServices services)
        {
            _services = services;
            _services.NavigateToAnken = OpenAnken;
            _services.NavigateToDocuments = OpenDocuments;
            _services.NavigateToMemory = OpenMemory;
            _services.NavigateToTodo = OpenTodo;
            _services.NavigateToProgress = OpenProgress;
            _services.NavigateToSalesProject = id => OpenProjectHub(id, ProjectTab.Overview);
            _services.NavigateToConsultation = OpenConsultation;
            _services.NavigateToConsultationHistory = OpenConsultationHistory;
            _services.NavigateToCostScenario = (scenario, origin) => OpenCost(scenario.Kind, scenario, origin);
            _services.NavigateToNewCostScenario = (kind, origin) => OpenCost(kind, null, origin);
            UiStyle.Apply(this);
            Text = AppInfo.Title + (AppServices.IsAlternateData ? " ［復元・別データ］" : "");
            var screen = Screen.PrimaryScreen.WorkingArea;
            ClientSize = new Size(Math.Min(1320, screen.Width - 40), Math.Min(860, screen.Height - 60));
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(1000, 640);

            // 右の本体は、「ホーム」と「案件一覧」を、タブのように切り替えて表示する。
            _homeView = BuildMain();
            _body.Controls.Add(_homeView);
            Controls.Add(_body);
            Controls.Add(BuildNav());

            KeyPreview = true;

            // Outlookのメールを落とすと、取り込み画面を開く。一覧の行に落とせば、その案件を選んだ状態で開く。
            AllowDrop = true;
            _grid.AllowDrop = true;
            DragEnter += (s, e) => e.Effect = MailDrop.IsOutlookMail(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
            _grid.DragEnter += (s, e) => e.Effect = MailDrop.IsOutlookMail(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
            DragDrop += (s, e) =>
            {
                if (MailDrop.IsOutlookMail(e.Data))
                {
                    BeginInvoke((Action)(() => OpenDroppedMail(null)));
                }
            };
            _grid.DragDrop += (s, e) =>
            {
                if (!MailDrop.IsOutlookMail(e.Data))
                {
                    return;
                }

                var pt = _grid.PointToClient(new Point(e.X, e.Y));
                var hit = _grid.HitTest(pt.X, pt.Y);
                var row = hit.RowIndex >= 0 ? _grid.Rows[hit.RowIndex].Tag as HomeRow : null;
                var ankenId = row == null ? (long?)null : row.Anken.Id;
                BeginInvoke((Action)(() => OpenDroppedMail(ankenId)));
            };

            _hoverTimer.Tick += (s, e) => ShowHover();
            _grid.CellMouseEnter += (s, e) =>
            {
                _hoverTimer.Stop();
                _hover.HidePreview();
                _hoverRow = e.RowIndex;
                if (e.RowIndex >= 0)
                {
                    _hoverTimer.Start();
                }
            };
            _grid.MouseLeave += (s, e) =>
            {
                _hoverTimer.Stop();
                _hover.HidePreview();
                _hoverRow = -1;
            };
            _grid.MouseDown += (s, e) =>
            {
                _hoverTimer.Stop();
                _hover.HidePreview();
            };
            Deactivate += (s, e) => _hover.HidePreview();
            Shown += (s, e) => { BeginInvoke((Action)StartupWork); _mailTimer.Start(); };
            _mailTimer.Tick += (s, e) => StartPeriodicMailTracking();
            FormClosing += (s, e) => HideToTrayIfChosen(e);
            ListenForShowRequests();
            FormClosed += (s, e) =>
            {
                _mailTimer.Stop();
                _mailTimer.Dispose();
                _showRequestWait?.Unregister(null);
                _showRequest?.Dispose();
                _tray?.Dispose(); // アイコンをトレイに残さない
                _hoverTimer.Stop();
                _hover.Dispose();
                _pinnedTips.Dispose();
            };

            _search.TextChanged += (s, e) => Reload(false); // 打つたびに資料の保管庫まで読まない
            Activated += (s, e) =>
            {
                Reload();
                if (_listView != null && _listView.Visible)
                {
                    _listView.Reload();
                }
            };
            Reload();
        }

        // ---- 本体の切り替え（ホーム／案件一覧） ----

        private void ShowView(Control view, Button? nav)
        {
            foreach (Control c in _body.Controls)
            {
                c.Visible = c == view;
            }

            SelectNav(nav);
            _current = view;
            _currentNav = nav;
        }

        private void SelectNav(Button? nav)
        {
            foreach (var b in _viewNavs)
            {
                var selected = b == nav;
                b.BackColor = selected ? NavSelected : Color.White;
                b.Font = new Font("BIZ UDPGothic", 11F, selected ? FontStyle.Bold : FontStyle.Regular);
            }
        }

        private void ShowHomeView()
        {
            DiscardEmbedded();
            ShowView(_homeView!, _navHome!);
            Reload();
        }

        private void ShowListView()
        {
            DiscardEmbedded();
            if (_listView == null)
            {
                _listView = new AnkenListView(_services, OpenAnken);
                _body.Controls.Add(_listView);
            }
            else
            {
                _listView.Reload();
            }

            ShowView(_listView, _navList!);
        }

        // ---- 本体の中に表示する画面（別の窓は開かない） ----

        // 左のメニューから画面を開く。前に開いていた画面は片づける。
        private void OpenEmbedded(Form view, Button? nav)
        {
            DiscardEmbedded();
            AttachEmbedded(view, nav);
        }

        private void AttachEmbedded(Form view, Button? nav)
        {
            EmbeddedForm.Prepare(view);
            _body.Controls.Add(view);
            _embedded.Add(view);
            view.FormClosed += (s, e) => OnEmbeddedClosed(view);
            view.Show();
            ShowView(view, nav);
        }

        // 左のメニューで別の画面へ移ると、開いていた画面は片づける（保存していない入力も消える）。
        // 案件画面と、案件ごとの画面に保存していない入力があれば、先に確かめる。いま見ている画面から順に聞く。
        private bool CanLeaveEmbedded()
        {
            foreach (var view in _embedded.OrderBy(f => f == _current ? 0 : 1).ToList())
            {
                if (view.IsDisposed) continue;
                var ok = view is ProjectHubForm hub ? hub.ConfirmLeave()
                    : view is IProjectScopedView scoped ? scoped.ConfirmLeave()
                    : !(view is ILeaveConfirm guard) || guard.ConfirmLeave();
                if (!ok) return false;
            }

            return true;
        }

        private void DiscardEmbedded()
        {
            _closingEmbedded = true;
            try
            {
                foreach (var f in _embedded.ToList())
                {
                    _body.Controls.Remove(f);
                    f.Dispose();
                }

                _embedded.Clear();
                _returnStack.Clear();
            }
            finally
            {
                _closingEmbedded = false;
            }
        }

        // Escや「戻る」で画面が閉じられたら、ひとつ前の表示へ戻る（無ければホーム）。
        private void OnEmbeddedClosed(Form view)
        {
            if (_closingEmbedded)
            {
                return;
            }

            _embedded.Remove(view);
            _body.Controls.Remove(view);
            if (_current != view)
            {
                return;
            }

            while (_returnStack.Count > 0)
            {
                var back = _returnStack.Pop();
                if (!back.Item1.IsDisposed && _body.Controls.Contains(back.Item1))
                {
                    ShowView(back.Item1, back.Item2);
                    RefreshCurrent();
                    return;
                }
            }

            ShowHomeView();
        }

        private void RefreshCurrent()
        {
            if (_current == _homeView)
            {
                Reload();
            }
            else if (_current == _listView && _listView != null)
            {
                _listView.Reload();
            }
            else if (_current is SalesProjectsForm projects)
            {
                projects.RefreshQuotes();
            }
            else if (_current is ProjectProgressForm progress)
            {
                progress.RefreshProgress(_returnProgressProjectId);
            }
            else if (_current is ProjectHubForm hub)
            {
                hub.RefreshActive();
            }
            else if (_current is AnkenDetailForm detail)
            {
                detail.RefreshAfterReturn();
            }
        }

        // 左のメニューから案件画面を開くときに最初に表示する案件：進行中で、最近更新したもの。無ければ新規。
        private Guid? LatestOpenProjectId() => _services.Db.ListSalesProjects().FirstOrDefault(p => !p.IsClosed)?.Id;

        /// <summary>
        /// 営業案件ごとの画面（進捗・記憶・資料・相談・ToDoなど）は、案件画面のタブとして開く。
        /// いま案件画面を見ていればタブを切り替え、案件画面から開いた見積から来たなら、その案件画面へ戻る。
        /// </summary>
        private void OpenProjectHub(Guid projectId, ProjectTab tab)
        {
            if (_current is ProjectHubForm current)
            {
                if (current.ProjectId == projectId) current.ShowTab(tab);
                else current.BeginInvoke(new Action(() => current.SwitchTo(projectId, tab))); // 押したボタンの画面を、その処理中に片づけない
                return;
            }

            if (_current is AnkenDetailForm detail && _returnStack.Count > 0
                && _returnStack.Peek().Item1 is ProjectHubForm back && back.ProjectId == projectId
                && !back.IsDisposed && _body.Controls.Contains(back))
            {
                back.ShowTab(tab);
                detail.Close(); // 閉じると、ひとつ前（この案件画面）へ戻り、表示を読み直す
                return;
            }

            if (_current != null) _returnStack.Push(Tuple.Create(_current, _currentNav));
            AttachEmbedded(new ProjectHubForm(_services, projectId, tab), _navSalesProjects);
        }

        /// <summary>案件画面を、本体の中に開く。閉じる（戻る）と、いま見ていた画面に戻る。</summary>
        public void OpenAnken(long ankenId)
        {
            if (_current != null)
            {
                _returnStack.Push(Tuple.Create(_current, _currentNav));
            }

            AttachEmbedded(new AnkenDetailForm(_services, ankenId), _currentNav);
        }

        private void OpenTodo(Guid? projectId)
        {
            if (projectId.HasValue)
            {
                OpenProjectHub(projectId.Value, ProjectTab.Todo);
                return;
            }

            if (_current != null) _returnStack.Push(Tuple.Create(_current, _currentNav));
            AttachEmbedded(new ExistingTodoForm(_services, projectId), _navTodo);
        }

        private void OpenMemory(Guid? projectId)
        {
            if (projectId.HasValue)
            {
                OpenProjectHub(projectId.Value, ProjectTab.Memory);
                return;
            }

            if (_current != null) _returnStack.Push(Tuple.Create(_current, _currentNav));
            AttachEmbedded(new ProjectMemoryForm(_services, projectId), _currentNav);
        }

        private void OpenConsultationHistory(Guid? projectId)
        {
            if (projectId.HasValue)
            {
                OpenProjectHub(projectId.Value, ProjectTab.ConsultationHistory);
                return;
            }

            if (_current != null) _returnStack.Push(Tuple.Create(_current, _currentNav));
            AttachEmbedded(new ProjectConsultationHistoryForm(_services, projectId), _currentNav);
        }

        private void OpenConsultation(Guid? projectId)
        {
            if (projectId.HasValue)
            {
                OpenProjectHub(projectId.Value, ProjectTab.Consultation);
                return;
            }

            if (_current != null) _returnStack.Push(Tuple.Create(_current, _currentNav));
            AttachEmbedded(new ProjectConsultationForm(_services, projectId), _currentNav);
        }

        private void OpenProgress(Guid? projectId)
        {
            if (_current is AnkenDetailForm detail && _returnStack.Count > 0
                && _returnStack.Peek().Item1 is ProjectProgressForm progress
                && !progress.IsDisposed && _body.Controls.Contains(progress))
            {
                _returnProgressProjectId = projectId;
                try
                {
                    detail.Close();
                }
                finally
                {
                    _returnProgressProjectId = null;
                }

                return;
            }

            if (projectId.HasValue)
            {
                OpenProjectHub(projectId.Value, ProjectTab.Progress);
                return;
            }

            if (_current != null) _returnStack.Push(Tuple.Create(_current, _currentNav));
            AttachEmbedded(new ProjectProgressForm(_services, projectId), _currentNav);
        }

        /// <summary>
        /// 原価見積の画面を、いまの画面（案件画面・見積詳細）の上に重ねて開く（「原価見積」タブから）。保存データを開くか、ひも付け先を入れた新規。
        /// 帯の戻るボタンで閉じると、ひとつ前の画面へ戻り、一覧を読み直す。
        /// </summary>
        private void OpenCost(string kind, CostScenario? scenario, CostOrigin origin)
        {
            Form view;
            Button? nav;
            switch (kind)
            {
                case CostScenarioKinds.MultiLot:
                    view = new CostMultiLotForm(_services);
                    nav = _navCostMultiLot;
                    break;
                case CostScenarioKinds.Batch:
                    view = new CostBatchForm(_services);
                    nav = _navCostBatch;
                    break;
                default:
                    view = new CostCompareForm(_services);
                    nav = _navCostCompare;
                    break;
            }

            var costView = (ICostScenarioView)view;
            if (scenario != null && !costView.OpenSaved(scenario))
            {
                view.Dispose();
                MessageBox.Show(this, "この保存データは中身を読めないため、開けません。", "開けない", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (scenario == null) costView.PresetNew(origin);
            CostReturnStrip.Attach(view, origin);
            if (_current != null) _returnStack.Push(Tuple.Create(_current, _currentNav));
            AttachEmbedded(view, nav);
        }

        private void OpenDocuments(Guid? projectId)
        {
            if (projectId.HasValue)
            {
                OpenProjectHub(projectId.Value, ProjectTab.Documents);
                return;
            }

            if (_current != null) _returnStack.Push(Tuple.Create(_current, _currentNav));
            AttachEmbedded(new LocalDocumentsForm(_services, projectId), _navDocuments);
        }

        // ---- 左のメニュー ----

        private Control BuildNav()
        {
            // 左メニューの幅。最長の「見積書メールを品番へ取り込む」（太字の選択時）が1行に収まるように、250から290へ広げた（2026-12-11）。
            // 狭い画面では、上の「« メニューを畳む」で細くして表に幅を回せる（2026-12-14、NavMenu）。
            var outer = new Panel { Dock = DockStyle.Left, Width = NavMenu.ExpandedWidth, BackColor = Color.White };
            var nav = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(12, 0, 12, 12), AutoScroll = true };
            var toggle = new Button
            {
                Dock = DockStyle.Top,
                Height = 34,
                FlatStyle = FlatStyle.Flat,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(90, 96, 100),
                BackColor = Color.White,
                TabStop = false,
            };
            toggle.FlatAppearance.BorderSize = 0;
            var tips = new ToolTip();
            void ApplyNav(bool collapsed)
            {
                nav.Visible = !collapsed;
                outer.Width = collapsed ? NavMenu.CollapsedWidth : NavMenu.ExpandedWidth;
                toggle.Text = collapsed ? "»" : "« メニューを畳む";
                toggle.TextAlign = collapsed ? ContentAlignment.MiddleCenter : ContentAlignment.MiddleLeft;
                tips.SetToolTip(toggle, collapsed ? "メニューを広げる" : "メニューを畳んで、表に幅を回す");
            }
            bool initial;
            try { initial = NavMenu.IsCollapsed(_services.Db); }
            catch (Microsoft.Data.Sqlite.SqliteException) { initial = false; }
            toggle.Click += (s, e) =>
            {
                var collapsed = nav.Visible;
                ApplyNav(collapsed);
                try { NavMenu.Set(_services.Db, collapsed); }
                catch (Microsoft.Data.Sqlite.SqliteException) { /* 覚えておけなくても、畳む・広げるはできる */ }
            };

            var brand = new Label
            {
                Text = AppInfo.Name,
                Font = new Font("BIZ UDPGothic", 16F, FontStyle.Bold),
                Dock = DockStyle.Top,
                Height = 44,
                Padding = new Padding(4, 8, 0, 0),
            };
            var sub = new Label { Text = "見積・案件管理　" + AppInfo.Version, Dock = DockStyle.Top, Height = 30, Padding = new Padding(6, 0, 0, 0), ForeColor = Color.FromArgb(90, 96, 100) };

            _workspace.Dock = DockStyle.Bottom;
            _workspace.Height = 110;
            _workspace.Padding = new Padding(4);
            _workspace.ForeColor = Color.FromArgb(90, 96, 100);

            // Dockの積み順: あとから足したものが手前（上）に来るので、逆順に足す。
            var items = new List<Control>
            {
                Section("案件"),
                (_navHome = ViewNavButton("ホーム（要対応）", true, () => ShowHomeView())),
                (_navSalesProjects = ViewNavForm("営業案件", () => new ProjectHubForm(_services, LatestOpenProjectId()))),
                (_navList = ViewNavButton("案件一覧", false, () => ShowListView())),
                (_navRemind = ViewNavButton("催促が必要な案件", false, () => OpenReminderBatch())),
                (_navCostCompare = ViewNavForm("見積の新旧比較（原価内訳）", () => new CostCompareForm(_services))),
                (_navCostMultiLot = ViewNavForm("複数Lot見積（数量別の単価）", () => new CostMultiLotForm(_services))),
                (_navCostBatch = ViewNavForm("複数品番同時比較（一斉改定）", () => new CostBatchForm(_services))),
                ViewNavForm("横断検索", () => new SearchForm(_services)),
                Section("資料"),
                (_navDocuments = ViewNavForm("資料・未分類", () => new LocalDocumentsForm(_services))),
                ViewNavForm("ファイル管理（二重Explorer）", () => new WorkspaceExplorerForm(_services)),
                ViewNavForm("共通知識ライブラリ", () => new KnowledgeForm(_services)), // DECISIONS 27、KNOWLEDGE_LIBRARY.md
                Section("メール"),
                (_navMailImport = ViewNavForm("見積書メールを品番へ取り込む", () => new ImportMailForm(_services, null))),
                ViewNavForm("受信メールを品番へ仕分け", () => new TriageForm(_services)),
                Section("ToDo・AI"),
                (_navTodo = ViewNavForm("既存ToDoとの連携", () => new ExistingTodoForm(_services))),
                ViewNavForm("AI相談（手動連携）", () => new ManualAiForm(_services)),
                Section("集計・出力"),
                ViewNavForm("勝敗・粗利の集計", () => new ResultStatsForm(_services)),
                NavButton("一覧をExcelに書き出す", false, () => ExportList()),
                Section("登録・管理"),
                ViewNavForm("既存フォルダを取り込む", () => new ImportFolderForm(_services)),
                ViewNavForm("Explorerでの変更の点検", () => new FolderAuditForm(_services)), // DECISIONS 18、FOLDER_AUDIT.md
                ViewNavForm("調達先マスター", () => new SuppliersForm(_services)),
                ViewNavForm("得意先・種別", () => new ClientsForm(_services)),
                ViewNavForm("見積依頼書の既定値", () => new ItemDefaultsForm(_services)),
                ViewNavForm("資料の分類ルール", () => new ClassificationRulesForm(_services)),
                Section("設定"),
                NavButton("Outlookの接続を確認", false, () => CheckOutlook()),
                (_navBackup = ViewNavForm("データ一式の控え・復元", () => new WorkspaceBackupForm(_services))),
                ViewNavForm("設定・DBの控え", () => new SettingsForm(_services)),
            };
            var spacer = new Panel { Dock = DockStyle.Top, Height = 16 };

            _mailNotice.Dock = DockStyle.Bottom;
            _mailNotice.Height = 64;
            _mailNotice.Padding = new Padding(4);
            _mailNotice.Visible = false;
            _mailNotice.Cursor = Cursors.Hand;
            _mailNotice.Click += (s, e) => ShowMailNoticeErrors();
            nav.Controls.Add(_mailNotice); // 下に積む：先に足したものが上（案件フォルダの場所の上）
            nav.Controls.Add(_workspace);
            for (var i = items.Count - 1; i >= 0; i--)
            {
                nav.Controls.Add(items[i]);
            }

            nav.Controls.Add(spacer);
            nav.Controls.Add(sub);
            nav.Controls.Add(brand);
            outer.Controls.Add(nav);
            outer.Controls.Add(toggle); // Dock Top：あとから足したので一番上
            ApplyNav(initial);
            return outer;
        }

        // 本体の表示を切り替えるメニュー（別の窓は開かない）。選ばれている間は、色と太字で示す。
        private Button ViewNavButton(string text, bool selected, Action show)
        {
            var b = NavButton(text, selected, null);
            b.Click += (s, e) =>
            {
                if (CanLeaveEmbedded()) show();
            };
            _viewNavs.Add(b);
            return b;
        }

        // 本体の中に、画面（Form）を開くメニュー。
        private Button ViewNavForm(string text, Func<Form> create)
        {
            Button? self = null;
            self = ViewNavButton(text, false, () => OpenEmbedded(create(), self));
            return self;
        }

        private static Label Section(string text)
        {
            return new Label
            {
                Text = text,
                Dock = DockStyle.Top,
                Height = 30,
                Padding = new Padding(6, 10, 0, 0),
                ForeColor = Color.FromArgb(90, 96, 100),
                Font = new Font("BIZ UDPGothic", 9.5F, FontStyle.Bold),
            };
        }

        private Button NavButton(string text, bool selected, Action? action)
        {
            var b = new Button
            {
                Text = text,
                Dock = DockStyle.Top,
                Height = 40,
                FlatStyle = FlatStyle.Flat,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(10, 0, 0, 0),
                BackColor = selected ? NavSelected : Color.White,
                ForeColor = UiStyle.Text,
                Font = new Font("BIZ UDPGothic", 11F, selected ? FontStyle.Bold : FontStyle.Regular),
                UseVisualStyleBackColor = false,
                Margin = new Padding(0),
            };
            b.FlatAppearance.BorderSize = 0;
            if (action != null)
            {
                b.Click += (s, e) =>
                {
                    action();
                    Reload();
                };
            }

            return b;
        }

        // ---- 右の本体 ----

        private Control BuildMain()
        {
            var main = new Panel { Dock = DockStyle.Fill, Padding = new Padding(24, 16, 24, 16) };

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 9 };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 106));
            _tilesRow = new RowStyle(SizeType.Absolute, TilesHeight);
            layout.RowStyles.Add(_tilesRow);
            _projectDueRow = new RowStyle(SizeType.Absolute, 0);
            layout.RowStyles.Add(_projectDueRow);
            _pinnedRow = new RowStyle(SizeType.Absolute, 0);
            layout.RowStyles.Add(_pinnedRow);
            _newMailRow = new RowStyle(SizeType.Absolute, 0);
            layout.RowStyles.Add(_newMailRow);
            _backupReminderRow = new RowStyle(SizeType.Absolute, 0);
            layout.RowStyles.Add(_backupReminderRow);
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
            layout.Controls.Add(BuildHeader(), 0, 0);
            layout.Controls.Add(BuildTiles(), 0, 1);
            // 帯（2〜5行目）は設定の並び順で置く（HOME_BANDS.md）。
            _bandControls[HomeBands.ProjectDue] = BuildProjectDue();
            _bandControls[HomeBands.Pinned] = BuildPinned();
            _bandControls[HomeBands.NewMail] = BuildNewMail();
            _bandControls[HomeBands.Backup] = BuildBackupReminder();
            var bandRow = FirstBandRow;
            foreach (var band in HomeBands.All) layout.Controls.Add(_bandControls[band.Key], 0, bandRow++);
            _homeLayout = layout;
            ApplyBandOrder();
            layout.Controls.Add(BuildTabs(), 0, 6);
            layout.Controls.Add(BuildGrid(), 0, 7);
            layout.Controls.Add(BuildHomeActions(), 0, 8);
            main.Controls.Add(layout);
            main.Resize += (s, e) => ApplyHomeCompact(main.ClientSize);
            return main;
        }

        // 狭い画面（1366×768など）では、ホームの一覧が1〜2行しか見えなかった（2026-12-14の自動確認の写真）。
        // 低いときはタイルの説明文を隠してタイルを低くし、狭いときは一覧の固定幅の列を細くして「案件」列に幅を回す。
        private const int TilesHeight = 112;
        private const int CompactTilesHeight = 80;
        internal const int CompactBelowHeight = 820;
        internal const int CompactBelowWidth = 1150;
        private RowStyle? _tilesRow;
        private readonly List<Label> _tileNotes = new List<Label>();
        private readonly List<(DataGridViewColumn Column, int Wide, int Narrow)> _gridWidths = new List<(DataGridViewColumn, int, int)>();
        private bool? _compactHeight;
        private bool? _compactWidth;

        private void ApplyHomeCompact(Size size)
        {
            if (size.Width <= 0 || size.Height <= 0) return;
            var low = size.Height < CompactBelowHeight;
            if (_compactHeight != low && _tilesRow != null)
            {
                _compactHeight = low;
                _tilesRow.Height = low ? CompactTilesHeight : TilesHeight;
                foreach (var note in _tileNotes) note.Visible = !low;
            }
            var narrow = size.Width < CompactBelowWidth;
            if (_compactWidth != narrow)
            {
                _compactWidth = narrow;
                foreach (var (column, wide, small) in _gridWidths) column.Width = narrow ? small : wide;
            }
        }

        private const int FirstBandRow = 2;
        private readonly Dictionary<string, Control> _bandControls = new Dictionary<string, Control>();
        private TableLayoutPanel? _homeLayout;
        private string? _appliedBandOrder;

        // 設定の並び順に帯を置き直す。行の高さ（RowStyle）は行の位置に付いたままなので、
        // 帯ごとの高さの参照先（_projectDueRow ほか）を新しい行に付け替え、今の高さも移す。
        // RowStyleを別の行へ入れ直すことはできない（同じ表に属するRowStyleは入れ替え不可）。
        private void ApplyBandOrder()
        {
            if (_homeLayout == null || _bandControls.Count != HomeBands.All.Count) return;
            IReadOnlyList<string> order;
            try { order = HomeBands.Order(_services.Db); }
            catch (Microsoft.Data.Sqlite.SqliteException) { order = HomeBands.Order((string?)null); }
            var joined = string.Join(",", order);
            if (joined == _appliedBandOrder) return;
            _appliedBandOrder = joined;
            var heights = new Dictionary<string, float>();
            foreach (var key in order) heights[key] = BandRowStyle(key)?.Height ?? 0;
            _homeLayout.SuspendLayout();
            var row = FirstBandRow;
            foreach (var key in order)
            {
                var style = _homeLayout.RowStyles[row];
                style.Height = heights[key];
                SetBandRowStyle(key, style);
                _homeLayout.SetRow(_bandControls[key], row);
                row++;
            }
            _homeLayout.ResumeLayout(true);
        }

        private RowStyle? BandRowStyle(string key)
        {
            switch (key)
            {
                case HomeBands.ProjectDue: return _projectDueRow;
                case HomeBands.Pinned: return _pinnedRow;
                case HomeBands.NewMail: return _newMailRow;
                case HomeBands.Backup: return _backupReminderRow;
                default: throw new ArgumentException("ホームの帯の名前が違います：" + key, nameof(key));
            }
        }

        private void SetBandRowStyle(string key, RowStyle style)
        {
            switch (key)
            {
                case HomeBands.ProjectDue: _projectDueRow = style; break;
                case HomeBands.Pinned: _pinnedRow = style; break;
                case HomeBands.NewMail: _newMailRow = style; break;
                case HomeBands.Backup: _backupReminderRow = style; break;
                default: throw new ArgumentException("ホームの帯の名前が違います：" + key, nameof(key));
            }
        }

        private Control BuildHomeActions()
        {
            // 2026-12-11：左メニューと同じ画面を開くだけだった「既存ToDoとの連携」「AI相談（手動連携）」は外した（Yasu承認）。
            // ドロップを受け付けるのはこの2つだけなので、広く取る。
            var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            foreach (var width in new[] { 50, 50 })
                actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, width));

            var mail = UiStyle.CreateButton("メール取込・ドロップ", false, 1);
            mail.Click += (s, e) => OpenEmbedded(new ImportMailForm(_services, null), _navMailImport);
            mail.AllowDrop = true;
            mail.DragEnter += (s, e) => e.Effect = MailDrop.IsOutlookMail(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
            mail.DragDrop += (s, e) =>
            {
                if (MailDrop.IsOutlookMail(e.Data))
                    BeginInvoke((Action)(() => OpenDroppedMail(null)));
            };

            var documents = UiStyle.CreateButton("資料取込・ドロップ", false, 1);
            _homeDocuments = documents;
            documents.Click += (s, e) => OpenDocuments(null);
            documents.AllowDrop = true;
            documents.DragEnter += (s, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true
                ? DragDropEffects.Copy : DragDropEffects.None;
            documents.DragDrop += (s, e) =>
            {
                if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths)
                {
                    BeginInvoke((Action)(() =>
                    {
                        var view = new LocalDocumentsForm(_services);
                        OpenEmbedded(view, _navDocuments);
                        view.ImportDroppedFiles(paths);
                    }));
                }
            };
            foreach (var button in new[] { mail, documents })
            {
                button.Dock = DockStyle.Fill;
                actions.Controls.Add(button);
            }

            return actions;
        }

        private Control BuildHeader()
        {
            var p = new Panel { Dock = DockStyle.Fill };
            var title = new Label { Text = "ホーム", Font = new Font("BIZ UDPGothic", 22F, FontStyle.Bold), Left = 0, Top = 0, Width = 175, Height = 40 };
            _subtitle.SetBounds(0, 42, 210, 24);
            _subtitle.ForeColor = Color.FromArgb(90, 96, 100);

            var register = UiStyle.CreateButton("案件を登録", true, 160);
            register.Top = 4;
            register.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            register.Click += (s, e) => StartRegistration();

            var caption = new Label { Text = "検索（品番・得意先・案件など）　Ctrl+F", AutoEllipsis = true, Width = 320, Height = 22, Top = 0, ForeColor = Color.FromArgb(90, 96, 100) };
            caption.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _search.Width = 320;
            _search.Top = 26;
            _search.Anchor = AnchorStyles.Top | AnchorStyles.Right;

            var description = new Label
            {
                Text = "回答待ちの案件を、回答期限の近い順に表示しています",
                Dock = DockStyle.Bottom,
                Height = 30,
                ForeColor = _subtitle.ForeColor,
            };
            p.Controls.AddRange(new Control[] { title, _subtitle, register, caption, _search, description });
            p.Resize += (s, e) =>
            {
                register.Left = p.ClientSize.Width - register.Width;
                _search.Left = register.Left - 16 - _search.Width;
                caption.Left = _search.Left;
            };
            return p;
        }

        private const int ProjectDueHeight = 56;

        // 期限が過ぎた・近い営業案件と、回答期限を過ぎた確認事項の知らせ。品番の回答期限（タイル）とは別に、案件の期限を示す。
        // 確認事項はこの帯にまとめる（帯を増やすと、狭い画面で一覧がさらに狭くなるため。PROJECT_QUESTIONS.md）。
        private Control BuildProjectDue()
        {
            _projectDue.Dock = DockStyle.Fill;
            _projectDue.Margin = new Padding(0, 0, 8, 6);
            _projectDue.Padding = new Padding(10, 4, 4, 4);
            _projectDue.BorderStyle = BorderStyle.FixedSingle;
            _projectDue.BackColor = Color.FromArgb(253, 243, 231);
            _projectDue.Visible = false;
            _projectDueText.Dock = DockStyle.Fill;
            _projectDueText.TextAlign = ContentAlignment.MiddleLeft;
            _projectDueText.AutoEllipsis = true;
            _projectDueText.Font = new Font("BIZ UDPGothic", 11F, FontStyle.Bold);
            var open = UiStyle.CreateButton("期限の近い案件を見る", false, 240);
            open.Dock = DockStyle.Right;
            open.Click += (s, e) => ShowProjectDeadlines();
            _deadlinesButton = open;
            var questions = UiStyle.CreateButton("確認事項を見る", false, 190);
            questions.Dock = DockStyle.Right;
            questions.Click += (s, e) => ShowOverdueQuestions();
            _questionsButton = questions;
            _projectDue.Controls.Add(_projectDueText);
            _projectDue.Controls.Add(questions);
            _projectDue.Controls.Add(open);
            return _projectDue;
        }

        private void ShowProjectDeadlines()
        {
            _deadlines = ProjectDeadlines.List(_services.Db.ListSalesProjects(), DateTime.Today);
            using (var form = new ProjectDeadlinesForm(_deadlines))
            {
                if (form.ShowDialog(this) == DialogResult.OK && form.SelectedProjectId.HasValue)
                {
                    OpenProjectHub(form.SelectedProjectId.Value, ProjectTab.Overview);
                }
            }
        }

        private void ShowOverdueQuestions()
        {
            _overdueQuestions = _services.Db.ListOverdueProjectQuestions(DateTime.Today);
            using (var form = new OverdueQuestionsForm(_overdueQuestions, DateTime.Today))
            {
                if (form.ShowDialog(this) == DialogResult.OK && form.SelectedProjectId.HasValue)
                {
                    OpenProjectHub(form.SelectedProjectId.Value, ProjectTab.Questions);
                }
            }
        }

        // ホームの帯を出すか（設定画面の「ホームの表示…」。HOME_BANDS.md）。読めなければ従来どおり出す。
        private bool BandShown(string key)
        {
            try { return HomeBands.IsShown(_services.Db, key); }
            catch (Microsoft.Data.Sqlite.SqliteException) { return true; }
        }

        private void ReloadProjectDue(DateTime today)
        {
            _deadlines = ProjectDeadlines.List(_services.Db.ListSalesProjects(), today);
            try { _overdueQuestions = _services.Db.ListOverdueProjectQuestions(today); }
            catch (Microsoft.Data.Sqlite.SqliteException) { _overdueQuestions = new List<ProjectQuestion>(); } // 読めなくてもホームは出す
            var overdue = _deadlines.Count(d => d.IsOverdue);
            var soon = _deadlines.Count - overdue;
            var questions = _overdueQuestions.Count;
            var visible = (_deadlines.Count > 0 || questions > 0) && BandShown(HomeBands.ProjectDue);
            if (_deadlinesButton != null) _deadlinesButton.Visible = _deadlines.Count > 0;
            if (_questionsButton != null) _questionsButton.Visible = questions > 0;
            _projectDue.Visible = visible;
            if (_projectDueRow != null)
            {
                _projectDueRow.Height = visible ? ProjectDueHeight : 0;
            }

            var parts = new List<string>();
            if (overdue > 0) parts.Add("▲ 期限を過ぎた営業案件 " + overdue + "件");
            if (soon > 0) parts.Add("○ " + ProjectDeadlines.SoonDays + "日以内に期限の営業案件 " + soon + "件");
            if (questions > 0) parts.Add("▲ 回答期限を過ぎた確認事項 " + questions + "件");
            _projectDueText.Text = string.Join("　／　", parts);
            _projectDueText.ForeColor = overdue > 0 || questions > 0 ? UiStyle.Danger : UiStyle.Text;
        }

        // 固定した案件の帯。ボタンの高さは44px。横に並べ、はみ出す分は横スクロールで見せる（最大8件）。
        private const int PinnedHeight = 74;

        private Control BuildPinned()
        {
            _pinned.Dock = DockStyle.Fill;
            _pinned.Margin = new Padding(0, 0, 8, 6);
            _pinned.Visible = false;
            var caption = new Label
            {
                Text = "★ 固定した案件",
                Dock = DockStyle.Left,
                Width = 140,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("BIZ UDPGothic", 11F, FontStyle.Bold),
            };
            _pinnedButtons.Dock = DockStyle.Fill;
            _pinnedButtons.WrapContents = false;
            _pinnedButtons.AutoScroll = true;
            _pinnedButtons.Padding = new Padding(0, 2, 0, 0);
            _pinned.Controls.Add(_pinnedButtons);
            _pinned.Controls.Add(caption);
            return _pinned;
        }

        private void ReloadPinned()
        {
            IReadOnlyList<SalesProject> pinned;
            IReadOnlyList<SalesProject> all;
            try
            {
                pinned = _services.Db.ListPinnedProjects();
                all = pinned.Count == 0 ? (IReadOnlyList<SalesProject>)Array.Empty<SalesProject>() : _services.Db.ListSalesProjects();
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is Microsoft.Data.Sqlite.SqliteException)
            {
                pinned = Array.Empty<SalesProject>();
                all = pinned;
            }

            _pinnedButtons.SuspendLayout();
            foreach (Control old in _pinnedButtons.Controls.Cast<Control>().ToList())
            {
                _pinnedButtons.Controls.Remove(old);
                old.Dispose();
            }

            var byId = all.ToDictionary(p => p.Id);
            foreach (var project in pinned)
            {
                var path = ProjectPaths.PathOf(project.Id, byId);
                var text = (project.IsClosed ? "【完了】" : "") + path;
                var button = UiStyle.CreateButton(text, false, 230);
                button.Height = 44;
                button.AutoEllipsis = true;
                button.Margin = new Padding(0, 0, 8, 0);
                _pinnedTips.SetToolTip(button, (string.IsNullOrEmpty(project.CustomerName) ? "" : project.CustomerName + " ＞ ") + path);
                var id = project.Id;
                button.Click += (s, e) => OpenProjectHub(id, ProjectTab.Overview);
                _pinnedButtons.Controls.Add(button);
            }

            _pinnedButtons.ResumeLayout();
            var showPinned = pinned.Count > 0 && BandShown(HomeBands.Pinned);
            _pinned.Visible = showPinned;
            if (_pinnedRow != null) _pinnedRow.Height = showPinned ? PinnedHeight : 0;
        }

        // ---- 新着のメール（DECISIONS.md 28「新着」の一部。HOME_NEW_MAIL.md） ----

        private const int NewMailMaxButtons = 6;

        private Control BuildNewMail()
        {
            _newMail.Dock = DockStyle.Fill;
            _newMail.Margin = new Padding(0, 0, 8, 6);
            _newMail.Visible = false;
            var caption = new Label
            {
                Text = "✉ 新着のメール",
                Dock = DockStyle.Left,
                Width = 140,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("BIZ UDPGothic", 11F, FontStyle.Bold),
            };
            var seenAll = UiStyle.CreateButton("すべて確認済みにする", false, 180);
            seenAll.Dock = DockStyle.Right;
            seenAll.Click += (s, e) =>
            {
                try { HomeNewMail.MarkAllSeen(_services.Db, DateTimeOffset.Now); }
                catch (Microsoft.Data.Sqlite.SqliteException) { return; }
                ReloadNewMail();
            };
            _newMailButtons.Dock = DockStyle.Fill;
            _newMailButtons.WrapContents = false;
            _newMailButtons.AutoScroll = true;
            _newMailButtons.Padding = new Padding(0, 2, 0, 0);
            _newMail.Controls.Add(_newMailButtons);
            _newMail.Controls.Add(seenAll);
            _newMail.Controls.Add(caption);
            return _newMail;
        }

        // 追跡で保存したメールのうち、まだ見ていないものを案件ごとに数え、ボタンにする。押すとその案件の資料を開き、その案件の分を確認済みにする。
        private void ReloadNewMail()
        {
            IReadOnlyList<NewMailGroup> groups;
            IReadOnlyList<SalesProject> all;
            try
            {
                var store = LocalDocumentStore.OpenExisting(Path.Combine(_services.WorkspaceRoot, "_案件デスク資料"));
                groups = store == null ? Array.Empty<NewMailGroup>() : HomeNewMail.Collect(_services.Db, store, DateTimeOffset.Now);
                all = groups.Count == 0 ? (IReadOnlyList<SalesProject>)Array.Empty<SalesProject>() : _services.Db.ListSalesProjects();
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException
                || ex is System.Runtime.Serialization.SerializationException || ex is ArgumentException || ex is NotSupportedException
                || ex is InvalidOperationException || ex is Microsoft.Data.Sqlite.SqliteException)
            {
                groups = Array.Empty<NewMailGroup>(); // 数えられなくても、ホームは開く
                all = Array.Empty<SalesProject>();
            }

            _newMailButtons.SuspendLayout();
            foreach (Control old in _newMailButtons.Controls.Cast<Control>().ToList())
            {
                _newMailButtons.Controls.Remove(old);
                old.Dispose();
            }

            var byId = all.ToDictionary(p => p.Id);
            foreach (var group in groups.Take(NewMailMaxButtons))
            {
                SalesProject? project;
                if (!byId.TryGetValue(group.ProjectId, out project)) continue;
                var path = ProjectPaths.PathOf(project.Id, byId);
                var button = UiStyle.CreateButton(HomeNewMail.ButtonText(path, group.Count), false, 230);
                button.Height = 44;
                button.AutoEllipsis = true;
                button.Margin = new Padding(0, 0, 8, 0);
                _pinnedTips.SetToolTip(button, (string.IsNullOrEmpty(project.CustomerName) ? "" : project.CustomerName + " ＞ ") + path
                    + "\r\n新着 " + group.Count + "通（最新 " + group.Latest.ToLocalTime().ToString("M/d HH:mm") + " に保存）。押すと資料を開き、確認済みにする。");
                var id = project.Id;
                button.Click += (s, e) =>
                {
                    try { HomeNewMail.MarkProjectSeen(_services.Db, id, DateTimeOffset.Now); }
                    catch (Microsoft.Data.Sqlite.SqliteException) { }
                    OpenProjectHub(id, ProjectTab.Documents);
                };
                _newMailButtons.Controls.Add(button);
            }

            if (groups.Count > NewMailMaxButtons)
            {
                var rest = groups.Skip(NewMailMaxButtons).Sum(g => g.Count);
                _newMailButtons.Controls.Add(new Label
                {
                    Text = "ほか " + (groups.Count - NewMailMaxButtons) + "案件・" + rest + "通",
                    AutoSize = false, Width = 160, Height = 44, TextAlign = ContentAlignment.MiddleLeft,
                });
            }

            _newMailButtons.ResumeLayout();
            var visible = _newMailButtons.Controls.Count > 0 && BandShown(HomeBands.NewMail);
            _newMail.Visible = visible;
            if (_newMailRow != null) _newMailRow.Height = visible ? PinnedHeight : 0;
        }

        // ---- データ一式の控えの催促（DECISIONS.md 29の一部。BACKUP_REMINDER.md） ----

        private const int BackupReminderHeight = 52;

        private Control BuildBackupReminder()
        {
            _backupReminder.Dock = DockStyle.Fill;
            _backupReminder.Margin = new Padding(0, 0, 8, 6);
            _backupReminder.Visible = false;
            _backupReminderText.Dock = DockStyle.Fill;
            _backupReminderText.TextAlign = ContentAlignment.MiddleLeft;
            _backupReminderText.AutoEllipsis = true;
            var open = UiStyle.CreateButton("控えを作る…", false, 160);
            open.Dock = DockStyle.Right;
            open.Click += (s, e) => OpenEmbedded(new WorkspaceBackupForm(_services), _navBackup);
            _backupReminder.Controls.Add(_backupReminderText);
            _backupReminder.Controls.Add(open);
            return _backupReminder;
        }

        // 間隔が過ぎた（または記録がない）ときだけ帯を出す。自動の控えが失敗していれば、その理由も出す。
        private void ReloadBackupReminder()
        {
            string? text = null;
            try
            {
                var now = DateTimeOffset.Now;
                var last = BackupReminder.LastAt(_services.Db);
                if (BackupReminder.IsDue(_services.BackupIntervalDays, last, now)) text = "💾 " + BackupReminder.ReminderText(last, now);
            }
            catch (Microsoft.Data.Sqlite.SqliteException) { }
            if (_autoBackupError != null) text = "💾 ▲ 起動時の自動の控えに失敗した：" + _autoBackupError;
            _backupReminderText.Text = text ?? "";
            _pinnedTips.SetToolTip(_backupReminderText, text == null ? "" : text + "\r\n間隔と自動の控えは「データ一式の控え・復元」で変えられる。");
            var visible = text != null && BandShown(HomeBands.Backup);
            _backupReminder.Visible = visible;
            if (_backupReminderRow != null) _backupReminderRow.Height = visible ? BackupReminderHeight : 0;
        }

        // 起動直後の処理：自動の控え（選んだときだけ）→ 起動時のメール追跡（選んだときだけ）の順に行う。
        /// <summary>どう開くか。Windowsにサインインしたときの自動起動ならトレイか最小化（Program が決める。AUTO_START.md）。</summary>
        internal StartupWindow StartWindow { get; set; }

        private void StartupWork()
        {
            RunAutoBackupIfDue();
            if (StartWindow == StartupWindow.Normal) WarnIfWorkspaceTooDeep();
            if (StartWindow == StartupWindow.Tray) HideToTray(); // 自動の控えの進み具合は見せてから、しまう
            StartMailCatchUp();
        }

        // 今の保存先が深すぎると、名前の長い案件で案件フォルダを作れない（WorkspacePathLimit）。
        // 同じ保存先については一度だけ知らせる。自動起動（最小化・トレイ）のときは出さず、次の通常の起動で知らせる。
        private void WarnIfWorkspaceTooDeep()
        {
            string root;
            string? message;
            try
            {
                root = _services.WorkspaceRoot;
                message = WorkspacePathLimit.Check(root);
                if (message == null || string.Equals(_services.Db.GetSetting(WorkspaceDepthWarnedKey), root, StringComparison.OrdinalIgnoreCase)) return;
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException || ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException || ex is System.Security.SecurityException)
            { return; }
            MessageBox.Show(this,
                "今の保存先は深い場所にあるため、名前の長い案件では案件フォルダを作れないことがあります。\r\n\r\n"
                + message + "\r\n\r\n今の保存先: " + root
                + "\r\n\r\n保存先は「設定・DBの控え」で変えられますが、今のフォルダの中身は移りません。"
                + "\r\nこの案内は、同じ保存先では次から出しません。",
                "保存先の深さ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            try { _services.Db.SetSetting(WorkspaceDepthWarnedKey, root); }
            catch (Microsoft.Data.Sqlite.SqliteException) { }
        }

        private const string WorkspaceDepthWarnedKey = "workspace_depth_warned";

        private void RunAutoBackupIfDue()
        {
            bool auto;
            string destination;
            int days;
            DateTimeOffset? last;
            try
            {
                auto = _services.AutoBackup;
                destination = _services.AutoBackupDestination;
                days = _services.BackupIntervalDays;
                last = BackupReminder.LastAt(_services.Db);
            }
            catch (Microsoft.Data.Sqlite.SqliteException) { return; }
            if (!BackupReminder.IsAutoDue(auto, destination, days, last, DateTimeOffset.Now)) return;

            if (!Directory.Exists(destination)) { _autoBackupError = "保存先が見つからない（" + destination + "）"; ReloadBackupReminder(); return; }
            var workspace = _services.WorkspaceRoot;
            if (!Directory.Exists(workspace)) { _autoBackupError = "保存ルートが見つからない"; ReloadBackupReminder(); return; }
            if (!MailSyncGate.TryEnter()) return; // メール追跡と同時に動かさない（次の起動でまた試す）
            try
            {
                Background.Run(this, "前回の控えから日数がたったので、データ一式の控えを自動で作っています。\r\n完了までファイルを編集しないでください。",
                    () => WorkspaceBackup.Create(_services.Db.Path, workspace, Path.Combine(AppServices.DataDir(), "mail-staging"), destination, DateTimeOffset.Now));
                BackupReminder.RecordSuccess(_services.Db, DateTimeOffset.Now);
                _autoBackupError = null;
            }
            catch (Exception ex)
            {
                _autoBackupError = ex.Message; // 起動は止めない。帯で知らせる
            }
            finally
            {
                MailSyncGate.Exit();
            }
            ReloadBackupReminder();
        }

        // 「資料・未分類」の未分類の件数を、ホームの資料ボタンに添える。保管庫がまだ無ければ件数を出さない（作りもしない）。
        private void ReloadUnassignedDocuments()
        {
            if (_homeDocuments == null) return;
            int? count = null;
            try
            {
                var store = LocalDocumentStore.OpenExisting(Path.Combine(_services.WorkspaceRoot, "_案件デスク資料"));
                count = store?.CountUnassigned();
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException
                || ex is System.Runtime.Serialization.SerializationException || ex is ArgumentException || ex is NotSupportedException)
            {
                count = null; // 件数が出せなくても、ホームは開く。資料画面を開けば理由が分かる。
            }

            _homeDocuments.Text = count.HasValue && count.Value > 0 ? "資料取込・ドロップ（未分類 " + count.Value + "件）" : "資料取込・ドロップ";
        }

        private Control BuildTiles()
        {
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Padding = new Padding(0, 4, 0, 4) };
            for (var i = 0; i < 4; i++)
            {
                t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            }

            t.Controls.Add(Tile("期限超過", _tileOverdue, "回答期限を過ぎています"), 0, 0);
            t.Controls.Add(Tile("本日期限", _tileToday, "今日中に回答が必要です"), 1, 0);
            t.Controls.Add(Tile("3日以内", _tileSoon, "あと1〜3日で期限です"), 2, 0);
            t.Controls.Add(Tile("回答待ち", _tileWaiting, "未回答の調達先がある案件"), 3, 0);
            return t;
        }

        private Control Tile(string caption, Label number, string note)
        {
            var p = new Panel { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.White, Margin = new Padding(0, 0, 8, 0), Padding = new Padding(10, 6, 4, 4) };
            var tag = new Label { Text = caption, Dock = DockStyle.Top, Height = 26, Font = new Font("BIZ UDPGothic", 11F, FontStyle.Bold), ForeColor = UiStyle.Primary };
            number.Dock = DockStyle.Top;
            number.Height = 34;
            number.Font = new Font("BIZ UDPGothic", 19F, FontStyle.Bold);
            var n = new Label { Text = note, Dock = DockStyle.Top, Height = 24, ForeColor = Color.FromArgb(90, 96, 100) };
            _tileNotes.Add(n);
            p.Controls.Add(n);
            p.Controls.Add(number);
            p.Controls.Add(tag);
            return p;
        }

        private Control BuildTabs()
        {
            var p = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 1, Padding = new Padding(0, 4, 0, 0) };
            SetupTab(_tabNeeds, HomeFilter.NeedsAction);
            SetupTab(_tabAll, HomeFilter.All);
            SetupTab(_tabAnswered, HomeFilter.Answered);
            SetupTab(_tabWeek, HomeFilter.DueThisWeek);
            SetupTab(_tabClosed, HomeFilter.Closed);
            SetupTab(_tabExpiring, HomeFilter.QuoteExpiring);
            var tabs = new[] { _tabNeeds, _tabWeek, _tabAll, _tabAnswered, _tabExpiring, _tabClosed };
            for (var i = 0; i < tabs.Length; i++)
            {
                p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, i >= 4 ? 18 : 16));
                p.Controls.Add(tabs[i], i, 0);
            }
            return p;
        }

        private void SetupTab(Button b, HomeFilter filter)
        {
            b.Height = UiStyle.ButtonHeight;
            b.Dock = DockStyle.Fill;
            b.FlatStyle = FlatStyle.Flat;
            b.UseVisualStyleBackColor = false;
            b.FlatAppearance.BorderColor = UiStyle.Primary;
            b.Margin = new Padding(0, 0, 4, 4);
            b.Click += (s, e) =>
            {
                _filter = filter;
                Reload();
            };
        }

        private Control BuildGrid()
        {
            var host = new Panel { Dock = DockStyle.Fill };

            _grid.Dock = DockStyle.Fill;
            _grid.ReadOnly = true;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.AllowUserToResizeRows = false;
            _grid.RowHeadersVisible = false;
            _grid.BackgroundColor = Color.White;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.MultiSelect = false;
            _grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
            _grid.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            _grid.DefaultCellStyle.Padding = new Padding(4);
            _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;

            _grid.BorderStyle = BorderStyle.FixedSingle;
            _grid.EnableHeadersVisualStyles = false;
            _grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(228, 231, 226);
            _grid.ColumnHeadersDefaultCellStyle.ForeColor = UiStyle.Text;
            _grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(247, 248, 246);
            _grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;

            var state = AddColumn("状態", 150, 145);
            AddColumn("回答期限", 140, 105);
            AddColumn("得意先・種別", 200, 140);
            var wide = AddColumn("案件", 300);
            wide.MinimumWidth = 110;
            wide.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            AddColumn("回答状況", 240, 175);
            var action = new DataGridViewButtonColumn
            {
                HeaderText = "次の操作",
                UseColumnTextForButtonValue = false,
                Width = 140,
                FlatStyle = FlatStyle.Flat,
                SortMode = DataGridViewColumnSortMode.NotSortable,
            };
            _grid.Columns.Add(action);
            _gridWidths.Add((action, 140, 115));
            // 拡大表示では、実際に描画するフォントとDPIで旧来の列幅に必要分を足す。
            void FitStatusAndAction()
            {
                if (!_grid.IsHandleCreated) return;
                using (var graphics = _grid.CreateGraphics())
                using (var bold = new Font("BIZ UDPGothic", 11F, FontStyle.Bold))
                {
                    var padding = _grid.DefaultCellStyle.Padding.Horizontal + (int)Math.Ceiling(10 * graphics.DpiX / 96f);
                    var statusWidth = Math.Max(
                        TextRenderer.MeasureText(graphics, "▲ 期限超過 12日", bold).Width,
                        TextRenderer.MeasureText(graphics, "－ 客先提出済み", bold).Width);
                    state.Width = Math.Max(state.Width, statusWidth + padding);
                    action.Width = Math.Max(action.Width, TextRenderer.MeasureText(graphics, "催促メールを作成", _grid.Font).Width + padding);
                }
            }

            _grid.HandleCreated += (s, e) => FitStatusAndAction();
            _grid.DpiChangedAfterParent += (s, e) => FitStatusAndAction();

            _grid.CellContentClick += (s, e) =>
            {
                if (e.RowIndex >= 0 && e.ColumnIndex == _grid.Columns.Count - 1)
                {
                    var row = _grid.Rows[e.RowIndex].Tag as HomeRow;
                    if (row != null && row.CanRemind)
                    {
                        Remind(row);
                    }
                    else
                    {
                        OpenDetail(e.RowIndex);
                    }
                }
            };
            _grid.CellDoubleClick += (s, e) =>
            {
                if (e.RowIndex >= 0)
                {
                    OpenDetail(e.RowIndex);
                }
            };

            _empty.Dock = DockStyle.Top;
            _empty.Height = 60;
            _empty.TextAlign = ContentAlignment.MiddleCenter;
            _empty.Font = new Font("BIZ UDPGothic", 12F);
            _empty.BackColor = Color.White;
            _empty.Visible = false;

            host.Controls.Add(_grid);
            host.Controls.Add(_empty);
            return host;
        }

        private DataGridViewColumn AddColumn(string header, int width, int narrowWidth = 0)
        {
            var col = new DataGridViewTextBoxColumn { HeaderText = header, Width = width, SortMode = DataGridViewColumnSortMode.NotSortable };
            _grid.Columns.Add(col);
            if (narrowWidth > 0) _gridWidths.Add((col, width, narrowWidth));
            return col;
        }

        // ---- 表示 ----

        private void Reload(bool dashboard = true)
        {
            var today = DateTime.Today;
            _allRows = Home.Build(_services.Db.ListAnkens(), _services.Db.ListAllAnkenSuppliers(), today);
            _labels = HierarchyLabels.Load(_services.Db);
            var summary = Home.Summarize(_allRows);

            _subtitle.Text = today.ToString("yyyy年M月d日", CultureInfo.GetCultureInfo("ja-JP")) + "（" + DayName(today) + "）";
            _tileOverdue.Text = summary.Overdue + " 件";
            _tileToday.Text = summary.Today + " 件";
            _tileSoon.Text = summary.Within3Days + " 件";
            _tileWaiting.Text = summary.Waiting + " 件";
            ReloadProjectDue(today);
            if (dashboard)
            {
                ApplyBandOrder();
                ReloadPinned();
                ReloadUnassignedDocuments();
                ReloadNewMail();
                ReloadBackupReminder();
            }

            Tab(_tabNeeds, "要対応 " + Home.Filter(_allRows, HomeFilter.NeedsAction, null).Count, _filter == HomeFilter.NeedsAction);
            Tab(_tabAll, "すべて " + _allRows.Count, _filter == HomeFilter.All);
            Tab(_tabAnswered, "回答済み " + Home.Filter(_allRows, HomeFilter.Answered, null).Count, _filter == HomeFilter.Answered);
            Tab(_tabWeek, "今週期限 " + Home.Filter(_allRows, HomeFilter.DueThisWeek, null).Count, _filter == HomeFilter.DueThisWeek);
            Tab(_tabExpiring, "見積の期限 " + Home.Filter(_allRows, HomeFilter.QuoteExpiring, null).Count, _filter == HomeFilter.QuoteExpiring);
            Tab(_tabClosed, "終了・保留 " + Home.Filter(_allRows, HomeFilter.Closed, null).Count, _filter == HomeFilter.Closed);
            if (_navRemind != null)
            {
                var n = Home.RemindCandidates(_allRows).Count;
                _navRemind.Text = n > 0 ? "催促が必要な案件（" + n + "件）" : "催促が必要な案件";
                _navRemind.Font = new Font("BIZ UDPGothic", 11F, n > 0 ? FontStyle.Bold : FontStyle.Regular);
            }

            var rows = FilteredRows();
            _grid.Rows.Clear();
            foreach (var r in rows)
            {
                var a = r.Anken;
                var title = Home.Title(a) + (string.IsNullOrWhiteSpace(a.PartName) ? "" : "\r\n" + a.PartName);
                var project = _labels!.Project(a.Id);
                if (project.Length > 0)
                {
                    title += "\r\n営業案件：" + project;
                }

                var progress = r.ProgressText();
                var idx = _grid.Rows.Add(
                    Home.StatusMark(r) + r.StatusText,
                    a.ReplyDueDate.ToString("MM/dd", CultureInfo.InvariantCulture) + "（" + DayName(a.ReplyDueDate) + "）",
                    a.ClientName,
                    title,
                    progress,
                    r.CanRemind ? "催促メールを作成" : "案件を開く");
                var row = _grid.Rows[idx];
                row.Tag = r;
                row.Cells[0].Style.Font = new Font("BIZ UDPGothic", 11F, FontStyle.Bold);
                if (r.NeedsAction && r.DaysToDue < 0)
                {
                    row.Cells[0].Style.ForeColor = UiStyle.Danger;
                }
            }

            _empty.Visible = rows.Count == 0;
            _empty.Text = _allRows.Count == 0
                ? "案件がまだありません。「案件を登録」から登録してください。"
                : (_search.Text.Trim().Length > 0 ? "検索に合う案件がありません。" : "この一覧に出す案件はありません。");

            _workspace.Text = "案件フォルダを作る場所:\r\n" + _services.WorkspaceRoot + (_services.IsDefaultWorkspace ? "（検証用のフォルダ）" : "");
        }

        // 今の絞り込みと検索に合う行。検索は、品番などに加えて得意先（会社）と営業案件の名前も見る。
        private IReadOnlyList<HomeRow> FilteredRows()
        {
            var labels = _labels ?? (_labels = HierarchyLabels.Load(_services.Db));
            return Home.Filter(_allRows, _filter, _search.Text, r => new[] { labels.Company(r.Anken.ClientId), labels.Project(r.Anken.Id) });
        }

        private static void Tab(Button b, string text, bool selected)
        {
            b.Text = text;
            b.BackColor = selected ? UiStyle.Primary : Color.White;
            b.ForeColor = selected ? Color.White : UiStyle.Text;
            b.Font = new Font("BIZ UDPGothic", 11F, selected ? FontStyle.Bold : FontStyle.Regular);
        }

        private static string DayName(DateTime d)
        {
            return "日月火水木金土"[(int)d.DayOfWeek].ToString();
        }

        // Outlookとの接続の状態を調べて知らせる（起動しているか、オフライン作業中でないか、など）。
        private void CheckOutlook()
        {
            AnkenDesk.OutlookAccess.OutlookStatusCheck.Result r;
            try
            {
                r = Background.Run<AnkenDesk.OutlookAccess.OutlookStatusCheck.Result>(this, "Outlookの状態を調べています。\r\nしばらくお待ちください。",
                    () => AnkenDesk.OutlookAccess.OutlookStatusCheck.Run());
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(this, "調べられませんでした。\r\n\r\n" + ex.Message, "Outlookの接続", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (r.Error.Length > 0)
            {
                MessageBox.Show(this, "Outlookに接続できませんでした。\r\n\r\n" + r.Error + "\r\n\r\nデスクトップ版（クラシック）のOutlookが入っているか、確認してください。",
                    "Outlookの接続", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine("Outlookに接続できました。");
            sb.AppendLine();
            sb.AppendLine("・状態: " + (r.Running ? "起動中のOutlookに接続" : "未起動だったので、一時的に起動して確認（終了しました）"));
            sb.AppendLine("・バージョン: " + r.Version);
            if (r.Profile.Length > 0)
            {
                sb.AppendLine("・プロファイル: " + r.Profile);
            }

            sb.AppendLine("・オフライン作業: " + (r.Offline ? "はい（このままだと、送ったメールが送信トレイに残ります）" : "いいえ（オンライン）"));
            sb.AppendLine("・受信箱: " + r.InboxCount + " 通（未読 " + r.InboxUnread + " 通）");
            sb.AppendLine("・会話ID: " + (r.ConversationIdAvailable == true
                ? "取れます（返信を、送った依頼メールの会話で案件に結べます）"
                : r.ConversationIdAvailable == false
                    ? "取れませんでした（返信の会話での仕分けは使えません。品番・差出人での仕分けになります）"
                    : "調べられませんでした（受信箱が空など）"));
            MessageBox.Show(this, sb.ToString(), "Outlookの接続", MessageBoxButtons.OK, r.Offline ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }

        // ドロップのあとで（ドラッグが終わってから）、Outlookで選ばれているメールを取り込む画面を開く。
        private void OpenDroppedMail(long? ankenId)
        {
            if (!ankenId.HasValue)
            {
                // 案件が決まっていないとき: 新しい案件として登録するか、既存の案件に取り込むか。
                using (var choice = new DropChoiceForm())
                {
                    if (choice.ShowDialog(this) != DialogResult.OK)
                    {
                        return;
                    }

                    if (choice.Selected == DropChoiceForm.Choice.NewAnken)
                    {
                        RegisterFromDroppedMail();
                        return;
                    }
                }
            }

            var previousNav = _currentNav ?? (_homeView?.Visible == true ? _navHome : null);
            SelectNav(_navMailImport);
            try
            {
                using (var dlg = new ImportMailForm(_services, ankenId, true))
                {
                    dlg.ShowDialog(this);
                }
            }
            finally
            {
                SelectNav(previousNav);
            }

            Reload();
        }

        // Outlookで選ばれているメール（先頭の1通）を取り出して、新しい案件の登録画面を開く。
        private void RegisterFromDroppedMail()
        {
            InboundMail? mail;
            try
            {
                var mails = Background.Run<IReadOnlyList<InboundMail>>(this, "Outlookで選んだメールを読んでいます。\r\nしばらくお待ちください。", () =>
                {
                    using (var inbox = new AnkenDesk.OutlookAccess.OutlookInbox())
                    {
                        return inbox.GetSelected(5);
                    }
                });
                mail = mails.FirstOrDefault();
                if (mails.Count > 1)
                {
                    MessageBox.Show(this, "メールが " + mails.Count + " 通 選ばれています。先頭の1通（" + mail!.Subject + "）から登録します。", "新しい案件として登録", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(this, "Outlookのメールを読めませんでした。\r\n\r\n" + ex.Message, "新しい案件として登録", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (mail == null)
            {
                MessageBox.Show(this, "Outlookで選ばれているメールが見つかりませんでした。", "新しい案件として登録", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            StagedClientMail staged;
            try
            {
                staged = StagedClientMail.Stage(this, mail);
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(this, "メールを取り出せませんでした。\r\n\r\n" + ex.Message, "新しい案件として登録", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            using (var dlg = new RegisterForm(_services, null, staged))
            {
                dlg.ShowDialog(this);
            }

            Reload();
        }

        // ホーム一覧の行にマウスを置いて少し待つと、その案件の見積書の1ページ目を出す。
        private void ShowHover()
        {
            _hoverTimer.Stop();
            if (_hoverRow < 0 || _hoverRow >= _grid.Rows.Count)
            {
                return;
            }

            var r = _grid.Rows[_hoverRow].Tag as HomeRow;
            if (r == null)
            {
                return;
            }

            var file = HoverPreview.FindQuoteFile(Path.Combine(_services.WorkspaceRoot, r.Anken.FolderPath));
            if (file != null)
            {
                _hover.ShowFor(file, Cursor.Position);
            }
        }

        private void OpenReminderBatch()
        {
            var rows = Home.RemindCandidates(_allRows);
            if (rows.Count == 0)
            {
                MessageBox.Show(this, "今、催促が必要な案件はありません。\r\n（見積依頼を送ったのに未回答の調達先があり、回答期限が明日以前の案件を出します）",
                    "催促が必要な案件", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            OpenEmbedded(new ReminderBatchForm(_services, rows), _navRemind);
        }

        // 今の絞り込み結果を、Excelに書き出す。保存先は、保存画面で選ぶ。
        private void ExportList()
        {
            var rows = FilteredRows();
            if (rows.Count == 0)
            {
                MessageBox.Show(this, "書き出す案件がありません。", "一覧をExcelに書き出す", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (var dlg = new SaveFileDialog
            {
                Title = "一覧をExcelに書き出す（今の絞り込み結果 " + rows.Count + " 件）",
                Filter = "Excelブック (*.xlsx)|*.xlsx",
                FileName = "案件一覧" + DateTime.Today.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".xlsx",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                OverwritePrompt = true,
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    ExcelExports.WriteAnkenList(dlg.FileName, rows);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    MessageBox.Show(this, "書き出せませんでした。\r\n（Excelで開いたままのときは、閉じてからやり直してください）\r\n\r\n" + ex.Message,
                        "一覧をExcelに書き出す", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                if (MessageBox.Show(this, rows.Count + " 件を書き出しました。\r\n\r\n" + dlg.FileName + "\r\n\r\nExcelで開きますか？", "一覧をExcelに書き出す",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
                }
            }
        }

        private void StartRegistration()
        {
            DialogResult choice;
            using (var dialog = new Form())
            {
                UiStyle.Apply(dialog);
                dialog.Text = "案件を登録";
                dialog.FormBorderStyle = FormBorderStyle.FixedDialog;
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.ClientSize = new Size(396, 200);
                dialog.MinimizeBox = false;
                dialog.MaximizeBox = false;
                dialog.ShowInTaskbar = false;

                var single = UiStyle.CreateButton("単独の品番を登録", true, 360);
                single.Location = new Point(18, 20);
                single.DialogResult = DialogResult.Yes;
                var multiple = UiStyle.CreateButton("親案件に複数品番を登録", false, 360);
                multiple.Location = new Point(18, 76);
                multiple.DialogResult = DialogResult.No;
                var cancel = UiStyle.CreateButton("キャンセル", false, 140);
                cancel.Location = new Point(238, 138);
                cancel.DialogResult = DialogResult.Cancel;
                dialog.Controls.AddRange(new Control[] { single, multiple, cancel });
                dialog.CancelButton = cancel;
                choice = dialog.ShowDialog(this);
            }

            if (choice == DialogResult.Yes)
            {
                using (var register = new RegisterForm(_services))
                    register.ShowDialog(this);
                Reload();
            }
            else if (choice == DialogResult.No)
            {
                // 親案件は、案件画面の「概要・品番」で新規に作る
                if (_current is ProjectHubForm hub)
                {
                    hub.SwitchTo(null, ProjectTab.Overview);
                    return;
                }

                if (_current != null) _returnStack.Push(Tuple.Create(_current, _currentNav));
                AttachEmbedded(new ProjectHubForm(_services, null), _navSalesProjects);
            }
        }

        // Ctrl+F: 検索へ、Ctrl+N: 案件を登録、F5: 読み直し
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.F))
            {
                _search.Focus();
                _search.SelectAll();
                return true;
            }

            if (keyData == (Keys.Control | Keys.N))
            {
                StartRegistration();
                return true;
            }

            if (keyData == Keys.F5)
            {
                Reload();
                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        // 見積依頼を送ったのに回答が無い調達先を選んだ状態で、催促メールの画面を開く。
        private void Remind(HomeRow r)
        {
            using (var dlg = new ComposeMailForm(_services, r.Anken, MailKind.Reminder, r.RemindSupplierIds.ToList()))
            {
                dlg.ShowDialog(this);
            }

            Reload();
        }

        private void OpenDetail(int rowIndex)
        {
            var r = _grid.Rows[rowIndex].Tag as HomeRow;
            if (r == null)
            {
                return;
            }

            OpenAnken(r.Anken.Id);
        }

        // ---- 起動時・定期のメール追跡（設定で選んだときだけ。Outlookが起動しているときだけ。MAIL_STARTUP_CATCHUP.md、MAIL_PERIODIC_TRACKING.md） ----

        private void StartMailCatchUp()
        {
            int watches;
            try
            {
                var skip = MailCatchUp.SkipReason(_services.TrackMailOnStartup, watches = MailCatchUp.EnabledWatches(_services.Db));
                if (skip != null)
                {
                    if (skip.Length > 0) ShowMailNotice(skip, new string[0]);
                    return;
                }
            }
            catch (Microsoft.Data.Sqlite.SqliteException) { return; }

            if (!Directory.Exists(_services.WorkspaceRoot))
            {
                ShowMailNotice("メール追跡（起動時）：保存ルートが見つからないため、行いませんでした。", new string[0]);
                return;
            }

            RunMailTracking("起動時", watches, 0);
        }

        /// <summary>1分ごとに呼ばれ、間隔が過ぎていれば定期の追跡を始める。行わないときは黙って次の回を待つ。</summary>
        private void StartPeriodicMailTracking()
        {
            if (MailSyncGate.IsBusy) return; // 起動時・「今すぐ追跡」・追跡画面の5分ごとの追跡が動いている
            bool enabled;
            int interval, watches;
            try
            {
                enabled = _services.TrackMailPeriodically;
                if (!enabled) return;
                interval = _services.TrackMailIntervalMinutes;
                watches = MailCatchUp.EnabledWatches(_services.Db);
            }
            catch (Microsoft.Data.Sqlite.SqliteException) { return; }

            if (!MailPeriodicTracking.IsDue(enabled, watches, interval, _lastMailRun, DateTimeOffset.Now)) return;
            if (!Directory.Exists(_services.WorkspaceRoot)) return; // 起動時の追跡・設定画面で知らせる。定期では毎回は出さない
            RunMailTracking("定期", watches, interval);
        }

        /// <summary>裏のSTAスレッドで MailTrackingEngine.Sync を1回行い、結果を左メニューの下に出す。intervalMinutes は定期のときだけ（0は起動時）。</summary>
        private void RunMailTracking(string label, int watches, int intervalMinutes)
        {
            if (!MailSyncGate.TryEnter()) return;
            _lastMailRun = DateTimeOffset.Now;
            var periodic = intervalMinutes > 0;
            if (!periodic) ShowMailNotice("メール追跡（起動時）：実行中…（追跡中の会話 " + watches + "件）", new string[0]); // 定期では前回の結果を残したまま裏で行う
            var root = Path.Combine(_services.WorkspaceRoot, "_案件デスク資料");
            var staging = Path.Combine(AppServices.DataDir(), "mail-staging");
            var db = _services.Db;
            var thread = new System.Threading.Thread(() =>
            {
                string text;
                System.Collections.Generic.IReadOnlyList<string> errors = new string[0];
                try
                {
                    using (var source = new AnkenDesk.OutlookAccess.OutlookInbox(attachOnly: true))
                    {
                        var result = MailTrackingEngine.Sync(db, new LocalDocumentStore(root), source, staging, DateTimeOffset.Now);
                        text = MailCatchUp.Describe(result, DateTimeOffset.Now, label);
                        errors = result.Errors.ToList();
                    }
                }
                catch (AnkenDesk.OutlookAccess.OutlookNotRunningException)
                {
                    text = periodic
                        ? MailPeriodicTracking.DescribeOutlookNotRunning(DateTimeOffset.Now, intervalMinutes)
                        : "メール追跡（起動時）：Outlookが起動していないため、行いませんでした。";
                }
                catch (Exception ex)
                {
                    text = "メール追跡（" + label + "）：▲ 失敗しました（ここを押すと詳細）";
                    errors = new[] { ex.Message };
                }
                finally
                {
                    MailSyncGate.Exit();
                }

                try
                {
                    if (!IsDisposed && IsHandleCreated) BeginInvoke((Action)(() => ShowMailNotice(text, errors)));
                }
                catch (InvalidOperationException) { } // 終了中
            });
            thread.SetApartmentState(System.Threading.ApartmentState.STA); // OutlookのCOMはSTAで使う
            thread.IsBackground = true;
            thread.Start();
        }

        // ---- タスクトレイ（設定で選んだときだけ。TRAY_RESIDENT.md） ----

        private void HideToTrayIfChosen(FormClosingEventArgs e)
        {
            if (e.Cancel) return;
            bool enabled, periodic;
            try
            {
                enabled = _services.CloseToTray;
                periodic = _services.TrackMailPeriodically;
            }
            catch (Microsoft.Data.Sqlite.SqliteException) { return; } // 設定が読めなければ従来どおり終了する

            if (!TrayResident.ShouldHide(enabled, e.CloseReason == CloseReason.UserClosing, _exitRequested)) return;
            e.Cancel = true;
            HideToTray(periodic);
        }

        // 自動起動でトレイに開くときにも使う
        private void HideToTray()
        {
            bool periodic;
            try { periodic = _services.TrackMailPeriodically; }
            catch (Microsoft.Data.Sqlite.SqliteException) { periodic = false; }
            HideToTray(periodic);
        }

        private void HideToTray(bool periodic)
        {
            _hover.HidePreview();
            var tray = EnsureTray();
            tray.Visible = true;
            Hide();
            if (!_trayNoticeShown)
            {
                _trayNoticeShown = true;
                tray.ShowBalloonTip(8000, "案件デスク", TrayResident.HiddenNotice(periodic), ToolTipIcon.Info);
            }
        }

        private NotifyIcon EnsureTray()
        {
            if (_tray != null) return _tray;
            var menu = new ContextMenuStrip();
            menu.Items.Add("開く", null, (s, e) => RestoreFromTray());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("終了", null, (s, e) => ExitFromTray());
            _tray = new NotifyIcon
            {
                Icon = Icon ?? System.Drawing.SystemIcons.Application,
                Text = "案件デスク",
                ContextMenuStrip = menu,
            };
            _tray.DoubleClick += (s, e) => RestoreFromTray();
            _tray.BalloonTipClicked += (s, e) => RestoreFromTray();
            return _tray;
        }

        private void RestoreFromTray()
        {
            if (IsDisposed) return;
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            if (_tray != null) _tray.Visible = false;
        }

        private void ExitFromTray()
        {
            _exitRequested = true;
            RestoreFromTray(); // 案件画面などの「保存していない変更」の確認が出たときに見えるように
            Close();
            if (!IsDisposed) _exitRequested = false; // 確認で取りやめた
        }

        // 2つ目の起動（Program.TryBecomeSingleInstance）からの知らせで、このウィンドウを前に出す。
        private void ListenForShowRequests()
        {
            try
            {
                _showRequest = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, TrayResident.ShowRequestName(AppServices.DataDir()));
                _showRequestWait = System.Threading.ThreadPool.RegisterWaitForSingleObject(_showRequest, (state, timedOut) =>
                {
                    try
                    {
                        if (!IsDisposed && IsHandleCreated) BeginInvoke((Action)RestoreFromTray);
                    }
                    catch (InvalidOperationException) { } // 終了中
                }, null, System.Threading.Timeout.Infinite, false);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is System.Threading.WaitHandleCannotBeOpenedException)
            {
                _showRequest = null; // 知らせを受け取れなくても動く。2つ目の起動は案内を出して終わる
            }
        }

        private void ShowMailNotice(string text, System.Collections.Generic.IReadOnlyList<string> errors)
        {
            _mailNoticeErrors = errors;
            _mailNotice.Text = text;
            _mailNotice.Visible = true;
        }

        private void ShowMailNoticeErrors()
        {
            if (_mailNoticeErrors.Count == 0) return;
            MessageBox.Show(this, string.Join("\r\n", _mailNoticeErrors.Take(30)) + (_mailNoticeErrors.Count > 30 ? "\r\n…ほか" + (_mailNoticeErrors.Count - 30) + "件" : ""),
                "メール追跡のエラー", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
