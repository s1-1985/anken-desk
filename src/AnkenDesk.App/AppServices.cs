using System;
using System.IO;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>画面から共通で使うもの（DBとWork spaceの場所）。</summary>
    internal sealed class AppServices : IDisposable
    {
        private const string WorkspaceKey = "workspace_root";

        public AnkenDb Db { get; }

        /// <summary>案件画面を、本体の中に開く（MainFormが設定する）。無いときは、各画面が別窓で開く。</summary>
        public Action<long>? NavigateToAnken { get; set; }
        public Action<Guid?>? NavigateToDocuments { get; set; }
        public Action<Guid?>? NavigateToMemory { get; set; }
        public Action<Guid?>? NavigateToTodo { get; set; }
        public Action<Guid?>? NavigateToProgress { get; set; }
        /// <summary>営業案件の案件画面（概要・品番）を開く。勝敗・粗利の集計の理由・教訓の一覧から使う。</summary>
        public Action<Guid>? NavigateToSalesProject { get; set; }
        public Action<Guid?>? NavigateToConsultation { get; set; }
        public Action<Guid?>? NavigateToConsultationHistory { get; set; }

        /// <summary>保存した原価見積を、その種類の画面で開く（案件画面の「原価見積」タブから）。</summary>
        public Action<CostScenario, CostOrigin>? NavigateToCostScenario { get; set; }

        /// <summary>原価見積を新しく作る画面を、ひも付け先（営業案件・見積）と品番を入れた状態で開く（種類、開いた元）。</summary>
        public Action<string, CostOrigin>? NavigateToNewCostScenario { get; set; }

        private static string? _alternateDataDirectory;
        public static bool IsAlternateData => _alternateDataDirectory != null;
        /// <summary>別データ起動（--data-dir）の置き場所。既定のデータなら null。</summary>
        public static string? AlternateDataDirectory => _alternateDataDirectory;
        public static void ConfigureDataDirectory(string[] args)
        {
            var resolved = DataDirectoryArguments.Resolve(args, DataDir());
            if (args.Length != 0) _alternateDataDirectory = resolved;
        }

        /// <summary>DB・控え・メールの一時保全を置く場所。別データ起動でも共通に使う。</summary>
        public static string DataDir()
        {
            return _alternateDataDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnkenDesk");
        }

        public AppServices()
        {
            var dir = DataDir();
            var dbPath = Path.Combine(dir, "anken.db");

            // 復元の予約があれば、DBを開く前に入れ替える（今のDBは「before-restore-…」として控えに残す）。
            var backupDir = Path.Combine(dir, "backup");
            try
            {
                DbBackup.ApplyPendingRestore(dbPath, backupDir, DateTime.Now);
            }
            catch (IOException)
            {
                // 入れ替えられなければ、今のDBのまま起動する（予約は残るので、次の起動でやり直す）。
            }

            // DBを開く前に、1日1回、控えを取る（失敗しても起動は続ける）。
            DbBackup.CreateDaily(dbPath, backupDir, DateTime.Now);
            Db = new AnkenDb(dbPath);

            // 初回は、本物のWork spaceではなくテスト用のフォルダにする（CLAUDE.md）。
            if (string.IsNullOrEmpty(Db.GetSetting(WorkspaceKey)))
            {
                Db.SetSetting(WorkspaceKey, DefaultWorkspaceRoot());
            }
        }

        /// <summary>案件フォルダを作る場所。設定で変えられる。</summary>
        public string WorkspaceRoot
        {
            get { return Db.GetSetting(WorkspaceKey) ?? DefaultWorkspaceRoot(); }
            set { Db.SetSetting(WorkspaceKey, value); }
        }

        public static string DefaultWorkspaceRoot()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                "案件デスク検証");
        }

        /// <summary>稼働中の既存ToDoのURL。案件内容はURLへ付加しない。</summary>
        public string ExistingTodoUrl
        {
            get { return Db.GetSetting("existing_todo_url") ?? ""; }
            set { Db.SetSetting("existing_todo_url", ExistingTodoBridge.ValidateUrl(value)); }
        }

        /// <summary>見積依頼メールのCC（空なら付けない。「;」区切りで複数）。</summary>
        public string DefaultCc
        {
            get { return Db.GetSetting("default_cc") ?? ""; }
            set { Db.SetSetting("default_cc", (value ?? "").Trim()); }
        }

        /// <summary>取り込んだメールに、Outlookのカテゴリ「案件デスク」を付けるか（初期値: 付けない）。</summary>
        public bool MarkCategory
        {
            get { return Db.GetSetting("mark_category") == "1"; }
            set { Db.SetSetting("mark_category", value ? "1" : "0"); }
        }

        /// <summary>起動時に、登録した会話のメールを追跡するか（初期値: しない）。Outlookが起動しているときだけ行う。</summary>
        public bool TrackMailOnStartup
        {
            get { return Db.GetSetting(MailCatchUp.SettingKey) == "1"; }
            set { Db.SetSetting(MailCatchUp.SettingKey, value ? "1" : "0"); }
        }

        /// <summary>アプリを開いている間、登録した会話のメールを定期的に追跡するか（初期値: しない）。Outlookが起動しているときだけ行う。MAIL_PERIODIC_TRACKING.md</summary>
        public bool TrackMailPeriodically
        {
            get { return Db.GetSetting(MailPeriodicTracking.SettingKey) == "1"; }
            set { Db.SetSetting(MailPeriodicTracking.SettingKey, value ? "1" : "0"); }
        }

        /// <summary>定期的な追跡の間隔（分。15/30/60。初期値30）。</summary>
        public int TrackMailIntervalMinutes
        {
            get { return MailPeriodicTracking.ParseInterval(Db.GetSetting(MailPeriodicTracking.IntervalKey)); }
            set { Db.SetSetting(MailPeriodicTracking.IntervalKey, MailPeriodicTracking.ParseInterval(value.ToString()).ToString()); }
        }

        /// <summary>閉じるボタンで終了せず、タスクトレイにしまうか（初期値: しない＝従来どおり終了）。TRAY_RESIDENT.md</summary>
        public bool CloseToTray
        {
            get { return Db.GetSetting(TrayResident.SettingKey) == "1"; }
            set { Db.SetSetting(TrayResident.SettingKey, value ? "1" : "0"); }
        }

        /// <summary>データ一式の控えを催促する間隔（日。0は催促しない。初期値7）。BACKUP_REMINDER.md</summary>
        public int BackupIntervalDays
        {
            get { return BackupReminder.ParseInterval(Db.GetSetting(BackupReminder.IntervalKey)); }
            set { Db.SetSetting(BackupReminder.IntervalKey, BackupReminder.ParseInterval(value.ToString()).ToString()); }
        }

        /// <summary>起動時、間隔が過ぎていればデータ一式の控えを自動で作るか（初期値: 作らない）。</summary>
        public bool AutoBackup
        {
            get { return Db.GetSetting(BackupReminder.AutoKey) == "1"; }
            set { Db.SetSetting(BackupReminder.AutoKey, value ? "1" : "0"); }
        }

        /// <summary>自動の控えの保存先（本人が選んだ、会社で許可されたフォルダ）。未設定は空。</summary>
        public string AutoBackupDestination
        {
            get { return Db.GetSetting(BackupReminder.DestinationKey) ?? ""; }
            set { Db.SetSetting(BackupReminder.DestinationKey, value ?? ""); }
        }

        /// <summary>客先見積書に載せる、自社の名前・担当者・連絡先。</summary>
        public string CompanyName
        {
            get { return Db.GetSetting("my_company") ?? ""; }
            set { Db.SetSetting("my_company", (value ?? "").Trim()); }
        }

        public string PersonName
        {
            get { return Db.GetSetting("my_person") ?? ""; }
            set { Db.SetSetting("my_person", (value ?? "").Trim()); }
        }

        public string Contact
        {
            get { return Db.GetSetting("my_contact") ?? ""; }
            set { Db.SetSetting("my_contact", (value ?? "").Trim()); }
        }

        public bool IsDefaultWorkspace
        {
            get { return string.Equals(WorkspaceRoot, DefaultWorkspaceRoot(), StringComparison.OrdinalIgnoreCase); }
        }

        /// <summary>設定が検証用フォルダのとき、まだ無ければ作る（本物のWork spaceは作らない）。</summary>
        public void EnsureDefaultWorkspaceExists()
        {
            if (IsDefaultWorkspace)
            {
                Directory.CreateDirectory(WorkspaceRoot);
            }
        }

        public AnkenRegistrar CreateRegistrar()
        {
            return new AnkenRegistrar(Db, WorkspaceRoot);
        }

        public void Dispose()
        {
            Db.Dispose();
        }
    }
}
