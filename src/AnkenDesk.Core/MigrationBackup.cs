using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace AnkenDesk.Core
{
    /// <summary>日次の控えとは別に、移行直前のSQLiteスナップショットを必ず残す。自動削除しない。</summary>
    public static class MigrationBackup
    {
        public static string DirectoryPath(string dbPath) => System.IO.Path.Combine(
            System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(dbPath))!, "backup", "migrations");

        // 呼び出し側が元DBのIMMEDIATEトランザクションを保持し、まだ書き込んでいない状態で呼ぶ。
        internal static string CreateRequired(string dbPath, long version, int targetVersion)
        {
            var directory = DirectoryPath(dbPath);
            Directory.CreateDirectory(directory);
            var name = "before-v" + version.ToString(CultureInfo.InvariantCulture) + "-to-v" + targetVersion.ToString(CultureInfo.InvariantCulture)
                + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N");
            var temporary = System.IO.Path.Combine(directory, name + ".tmp");
            var destination = System.IO.Path.Combine(directory, name + ".db");
            try
            {
                using (var source = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = System.IO.Path.GetFullPath(dbPath), Mode = SqliteOpenMode.ReadOnly, Pooling = false,
                }.ToString()))
                using (var copy = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = temporary, Pooling = false,
                }.ToString()))
                {
                    source.Open();
                    copy.Open();
                    // ファイルコピーではなくSQLite Backup APIで、WAL内の確定済みデータも含める。
                    source.BackupDatabase(copy);
                    using (var check = copy.CreateCommand())
                    {
                        check.CommandText = "PRAGMA quick_check";
                        if (!string.Equals(Convert.ToString(check.ExecuteScalar(), CultureInfo.InvariantCulture), "ok", StringComparison.Ordinal))
                            throw new InvalidDataException("移行前DBの控えの整合性を確認できませんでした。");
                        check.CommandText = "PRAGMA user_version";
                        if (Convert.ToInt64(check.ExecuteScalar(), CultureInfo.InvariantCulture) != version)
                            throw new InvalidDataException("移行前DBの控えの版が一致しません。");
                    }
                }
                File.Move(temporary, destination);
                return destination;
            }
            finally
            {
                // 作成途中の控えを復元候補にしない。完成した控えは移行失敗時にも残す。
                if (File.Exists(temporary))
                {
                    try { File.Delete(temporary); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        public static IReadOnlyList<BackupFile> List(string dbPath)
        {
            var directory = DirectoryPath(dbPath);
            if (!Directory.Exists(directory)) return new List<BackupFile>();
            return Directory.GetFiles(directory, "before-v*-to-v*.db").Select(path => new BackupFile
            {
                Path = path, At = File.GetLastWriteTime(path), Size = new FileInfo(path).Length,
            }).OrderByDescending(b => b.At).ToList();
        }
    }
}
