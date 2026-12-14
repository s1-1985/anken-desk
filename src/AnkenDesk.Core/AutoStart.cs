using System;
using System.Collections.Generic;
using System.Linq;

namespace AnkenDesk.Core
{
    /// <summary>
    /// Windowsにサインインしたときの自動起動（DECISIONS.md 24「常駐／手動起動切替」の一部）。
    /// 本人が設定画面で選んだときだけ、そのユーザーの「スタートアップ」（HKCU の Run）に1行登録する。PC全体の設定・管理者権限は使わない。
    /// 自動起動のときは --startup を付け、タスクトレイにしまう設定ならトレイで、そうでなければ最小化で開く。AUTO_START.md
    /// </summary>
    public static class AutoStart
    {
        public const string StartupArgument = "--startup";
        public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string BaseValueName = "AnkenDesk";

        /// <summary>起動引数から --startup を取り除く。残りは従来どおり --data-dir の解釈へ渡す。</summary>
        public static string[] StripStartupArgument(string[] args, out bool startedBySignIn)
        {
            if (args == null) throw new ArgumentNullException(nameof(args));
            startedBySignIn = args.Any(a => a == StartupArgument);
            return args.Where(a => a != StartupArgument).ToArray();
        }

        /// <summary>
        /// Run に登録する名前。既定データは "AnkenDesk"、別データ起動（試験用）は置き場所ごとの別の名前にし、互いに上書きしない。
        /// </summary>
        public static string ValueName(string? alternateDataDirectory) =>
            alternateDataDirectory == null ? BaseValueName
                : BaseValueName + "." + TrayResident.InstanceName(alternateDataDirectory).Substring("Local\\AnkenDesk.".Length);

        /// <summary>Run に登録するコマンド行。パスは引用符で囲む。</summary>
        public static string CommandLine(string executablePath, string? alternateDataDirectory)
        {
            if (string.IsNullOrWhiteSpace(executablePath)) throw new ArgumentException("実行ファイルの場所が分かりません。", nameof(executablePath));
            if (executablePath.Contains("\"") || (alternateDataDirectory != null && alternateDataDirectory.Contains("\"")))
                throw new ArgumentException("パスに引用符が含まれているため、自動起動を登録できません。");
            var line = "\"" + executablePath + "\" " + StartupArgument;
            if (alternateDataDirectory != null) line += " --data-dir \"" + alternateDataDirectory + "\"";
            return line;
        }

        /// <summary>登録済みの値が、このアプリのこのデータの自動起動か（大文字小文字・前後の空白は区別しない）。</summary>
        public static bool IsRegistered(string? storedValue, string expectedCommandLine) =>
            storedValue != null && string.Equals(storedValue.Trim(), expectedCommandLine.Trim(), StringComparison.OrdinalIgnoreCase);

        /// <summary>自動起動したとき、どう開くか。</summary>
        public static StartupWindow WindowFor(bool startedBySignIn, bool closeToTray) =>
            !startedBySignIn ? StartupWindow.Normal : closeToTray ? StartupWindow.Tray : StartupWindow.Minimized;
    }

    public enum StartupWindow
    {
        Normal,
        Minimized,
        Tray,
    }
}
