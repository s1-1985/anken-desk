using System;
using System.IO;

namespace AnkenDesk.Core.Tests
{
    /// <summary>テスト用の一時フォルダ。破棄時に消す。</summary>
    internal sealed class TempDir : IDisposable
    {
        public string Path { get; }

        public TempDir()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AnkenDeskTest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public void Dispose()
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            // Windowsでは、閉じた直後のファイルをウイルス対策などが短い間つかむことがある（GitHub ActionsのWindowsで発生）。
            // 後片付けは数回やり直し、それでも消せなければ一時フォルダを残す。テストの判定には関わらない。
            for (var attempt = 0; attempt < 10 && Directory.Exists(Path); attempt++)
            {
                try { Directory.Delete(Path, true); }
                catch (IOException) { System.Threading.Thread.Sleep(200); }
                catch (UnauthorizedAccessException) { System.Threading.Thread.Sleep(200); }
            }
        }
    }
}
