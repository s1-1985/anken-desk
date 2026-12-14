using System;
using System.Windows.Forms;
using AnkenDesk.Core;
using Microsoft.Win32;

namespace AnkenDesk.App
{
    /// <summary>
    /// このユーザーの「スタートアップ」（HKCU の Run）への登録・解除。設定画面で本人が選んだときだけ書く。AUTO_START.md
    /// 状態はDBではなくレジストリそのものを見る（タスクマネージャーの「スタートアップ」で無効にした・消した場合も、そのとおりに表示する）。
    /// </summary>
    internal static class AutoStartRegistry
    {
        private static string ExpectedCommandLine() => AutoStart.CommandLine(Application.ExecutablePath, AppServices.AlternateDataDirectory);
        private static string ValueName() => AutoStart.ValueName(AppServices.AlternateDataDirectory);

        /// <summary>このアプリ・このデータの自動起動が登録されているか。読めなければ false。</summary>
        public static bool IsEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(AutoStart.RunKeyPath, false))
                {
                    return AutoStart.IsRegistered(key?.GetValue(ValueName()) as string, ExpectedCommandLine());
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is System.IO.IOException)
            {
                return false;
            }
        }

        /// <summary>登録する／外す。失敗したときは例外（呼び出し側で知らせる）。</summary>
        public static void Set(bool enabled)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(AutoStart.RunKeyPath))
            {
                if (key == null) throw new InvalidOperationException("スタートアップの設定を開けませんでした。");
                if (enabled) key.SetValue(ValueName(), ExpectedCommandLine(), RegistryValueKind.String);
                else if (key.GetValue(ValueName()) != null) key.DeleteValue(ValueName(), false);
            }
        }
    }
}
