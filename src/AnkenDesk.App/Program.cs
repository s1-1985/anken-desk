using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    internal static class Program
    {
        // 同じデータでの二重起動を防ぐ（トレイにしまったまま、もう一度起動したとき。TRAY_RESIDENT.md）
        private static Mutex? _instance;

        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            AppServices services;
            bool startedBySignIn;
            try
            {
                // Windowsにサインインしたときの自動起動は --startup を付けて起動する（AUTO_START.md）
                args = AutoStart.StripStartupArgument(args, out startedBySignIn);
                AppServices.ConfigureDataDirectory(args);
                if (!TryBecomeSingleInstance(AppServices.DataDir())) return;
                services = new AppServices();
            }
            catch (Exception ex)
            {
                ReleaseSingleInstance();
                MessageBox.Show("DBを開けませんでした。\r\n\r\n" + ex.Message, "案件デスク", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            try
            {
                using (services)
                {
                    services.EnsureDefaultWorkspaceExists();
                    var form = new MainForm(services);
                    bool closeToTray;
                    try { closeToTray = services.CloseToTray; }
                    catch (Microsoft.Data.Sqlite.SqliteException) { closeToTray = false; }
                    form.StartWindow = AutoStart.WindowFor(startedBySignIn, closeToTray);
                    if (form.StartWindow != StartupWindow.Normal) form.WindowState = FormWindowState.Minimized;
                    Application.Run(form);
                }
            }
            finally
            {
                ReleaseSingleInstance();
            }
        }

        /// <summary>
        /// 同じデータで既に開いていれば、そちらのウィンドウを前に出すよう知らせて false を返す（このプロセスは終わる）。
        /// 判定そのものができないときは、従来どおり起動する。
        /// </summary>
        private static bool TryBecomeSingleInstance(string dataDirectory)
        {
            bool created;
            try
            {
                _instance = new Mutex(true, TrayResident.InstanceName(dataDirectory), out created);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is WaitHandleCannotBeOpenedException)
            {
                _instance = null;
                return true;
            }

            if (created) return true;
            _instance.Dispose();
            _instance = null;

            EventWaitHandle? show;
            if (EventWaitHandle.TryOpenExisting(TrayResident.ShowRequestName(dataDirectory), out show))
            {
                using (show) show.Set(); // 先に開いている方が、ウィンドウを前に出す
            }
            else
            {
                MessageBox.Show("案件デスクは既に起動しています。タスクバーかタスクトレイを確認してください。", "案件デスク", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }

            return false;
        }

        /// <summary>二重起動の防止を解く。再起動（Application.Restart）の前にも呼ぶ（新しいプロセスが起動できるように）。</summary>
        internal static void ReleaseSingleInstance()
        {
            var instance = _instance;
            _instance = null;
            if (instance == null) return;
            try { instance.ReleaseMutex(); }
            catch (ApplicationException) { } // このスレッドが持っていない
            instance.Dispose();
        }
    }
}
