using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace AnkenDesk.Core
{
    /// <summary>
    /// 閉じるボタンでタスクトレイにしまう（DECISIONS.md 24「タスクトレイ」の一部）と、同じデータでの二重起動の防止。
    /// 設定で選んだときだけしまう（初期値は従来どおり終了）。Windowsの起動時に自動で起動する設定は扱わない。TRAY_RESIDENT.md
    /// </summary>
    public static class TrayResident
    {
        public const string SettingKey = "close_to_tray";

        /// <summary>
        /// ウィンドウを閉じようとしたとき、終了せずにトレイへしまうか。
        /// 本人が閉じるボタン等で閉じたときだけしまう。トレイの「終了」・Windowsの終了・アプリ自身による終了では、しまわない。
        /// </summary>
        public static bool ShouldHide(bool enabled, bool closedByUser, bool exitRequested) => enabled && closedByUser && !exitRequested;

        /// <summary>
        /// 二重起動を防ぐための名前（同じログオンの中だけ）。データの置き場所ごとに別の名前にし、別データ起動（試験用）とは同時に開ける。
        /// </summary>
        public static string InstanceName(string dataDirectory)
        {
            var full = Path.GetFullPath(dataDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToUpperInvariant();
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(full));
                var sb = new StringBuilder("Local\\AnkenDesk.");
                for (var i = 0; i < 8; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        /// <summary>2つ目の起動が、先に開いているウィンドウを前に出すよう知らせるための名前。</summary>
        public static string ShowRequestName(string dataDirectory) => InstanceName(dataDirectory) + ".Show";

        /// <summary>初めてトレイにしまったときに一度だけ出す案内。</summary>
        public static string HiddenNotice(bool periodicTracking) =>
            "案件デスクはタスクトレイで動いています。"
            + (periodicTracking ? "メールの定期的な追跡を続けます。" : "")
            + "終わるときは、トレイのアイコンを右クリックして「終了」を選んでください。";
    }
}
