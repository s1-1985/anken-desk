using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    public sealed class ProjectMigrationTests
    {
        private static SqliteConnection Connect(string path)
        {
            var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
            conn.Open();
            return conn;
        }

        private static void Execute(SqliteConnection conn, string sql)
        {
            using (var cmd = conn.CreateCommand()) { cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
        }

        private static object? Scalar(SqliteConnection conn, string sql)
        {
            using (var cmd = conn.CreateCommand()) { cmd.CommandText = sql; return cmd.ExecuteScalar(); }
        }

        // v10で追加した2表だけを外した、旧v9と同じスキーマ・旧データを準備する。
        private static long CreateV9(string path)
        {
            long id;
            using (var db = new AnkenDb(path))
            {
                var client = db.AddClient("ダミー得意先");
                var input = new AnkenInput { ClientId = client.Id, PartNumber = "DUMMY-OLD", RequestDate = new DateTime(2026, 12, 1),
                    ReplyDueDate = new DateTime(2026, 12, 10) };
                input.Quantities.Add(new QuantityPattern { Kind = "試作", Quantity = 10, Unit = "個" });
                id = db.InsertAnken(input, "既存分類/20261201　DUMMY-OLD").Id;
                var supplier = db.AddSupplier("ダミー調達先", "D", "", "");
                db.AddSupplierToAnken(id, supplier.Id);
                var pattern = db.ListQuantities(id).Single();
                var answer = db.ListAnkenSuppliers(id).Single();
                answer.ReceivedAt = new DateTime(2026, 12, 2);
                db.SaveSupplierAnswer(answer, new[] { new Quote { SupplierId = supplier.Id, PatternId = pattern.Id, UnitPrice = 130m } });
                db.SaveNewVersion(answer, new[] { new Quote { SupplierId = supplier.Id, PatternId = pattern.Id, UnitPrice = 125m } }, true, "D　旧版.pdf");
                db.SaveClientPrices(id, new[] { new ClientPrice { PatternId = pattern.Id, AdoptedSupplierId = supplier.Id, SellingPrice = 200m } });
                db.SetAnkenStatus(id, AnkenStatus.Won);
                db.SetSetting("dummy-setting", "移行前の値");
            }
            using (var conn = Connect(path))
                Execute(conn, "DROP TABLE mail_scan_cursor; DROP TABLE tracked_mail_part; DROP TABLE tracked_mail; DROP TABLE mail_watch; DROP TABLE project_part; DROP TABLE sales_project_anken; DROP TABLE sales_project; DROP TABLE customer; ALTER TABLE client DROP COLUMN customer_id; DROP TABLE project_kind; PRAGMA user_version=9;");
            return id;
        }

        [Fact]
        public void V9_upgrade_keeps_ids_settings_and_paths_and_creates_a_restorable_v9_backup_once()
        {
            using (var t = new TempDir())
            {
                var path = Path.Combine(t.Path, "a.db");
                var id = CreateV9(path);
                string backup;
                using (var db = new AnkenDb(path))
                {
                    backup = db.LastMigrationBackupPath!;
                    Assert.True(File.Exists(backup));
                    Assert.Equal(id, Assert.Single(db.ListAnkens()).Id);
                    Assert.Equal("既存分類/20261201　DUMMY-OLD", db.ListAnkens().Single().FolderPath);
                    Assert.Equal("移行前の値", db.GetSetting("dummy-setting"));
                    Assert.Equal(AnkenStatus.Won, db.ListAnkens().Single().Status);
                    Assert.Equal(125m, Assert.Single(db.ListQuotes(id)).UnitPrice);
                    Assert.Equal(130m, Assert.Single(db.ListAnswerHistory(id, db.ListSuppliers().Single().Id)).Quotes.Single().UnitPrice);
                    Assert.Equal(200m, Assert.Single(db.ListClientPrices(id)).SellingPrice);
                    Assert.Empty(db.ListSalesProjects());
                    Assert.Empty(db.ListQuoteProjectLinks());
                }
                using (var old = Connect(backup))
                {
                    Assert.Equal(9L, Scalar(old, "PRAGMA user_version"));
                    Assert.Equal("ok", Scalar(old, "PRAGMA quick_check"));
                    Assert.Equal(id, Scalar(old, "SELECT id FROM anken"));
                    Assert.Equal(0L, Scalar(old, "SELECT count(*) FROM sqlite_master WHERE name='sales_project'"));
                }
                using (var db = new AnkenDb(path)) Assert.Null(db.LastMigrationBackupPath);
                Assert.Single(MigrationBackup.List(path));
                DbBackup.RequestRestore(backup, path);
                Assert.True(DbBackup.ApplyPendingRestore(path, Path.Combine(t.Path, "backup"), DateTime.Now));
                using (var restored = Connect(path)) Assert.Equal(9L, Scalar(restored, "PRAGMA user_version"));
            }
        }

        [Fact]
        public void Existing_daily_backup_does_not_replace_the_required_migration_snapshot()
        {
            using (var t = new TempDir())
            {
                var path = Path.Combine(t.Path, "a.db");
                CreateV9(path);
                var daily = DbBackup.CreateDaily(path, Path.Combine(t.Path, "backup"), DateTime.Now);
                Assert.NotNull(daily);
                using (var conn = Connect(path)) Execute(conn, "UPDATE settings SET value='日次控えの後の変更' WHERE key='dummy-setting'");
                using (var db = new AnkenDb(path))
                using (var backup = Connect(db.LastMigrationBackupPath!))
                    Assert.Equal("日次控えの後の変更", Scalar(backup, "SELECT value FROM settings WHERE key='dummy-setting'"));
                Assert.True(File.Exists(daily));
                Assert.Single(MigrationBackup.List(path));
            }
        }

        [Fact]
        public void Backup_failure_stops_before_any_schema_change()
        {
            using (var t = new TempDir())
            {
                var path = Path.Combine(t.Path, "a.db");
                CreateV9(path);
                Directory.CreateDirectory(Path.Combine(t.Path, "backup"));
                File.WriteAllText(MigrationBackup.DirectoryPath(path), "同名ファイルで保存先を塞ぐ");
                Assert.Throws<InvalidOperationException>(() => new AnkenDb(path));
                using (var conn = Connect(path))
                {
                    Assert.Equal(9L, Scalar(conn, "PRAGMA user_version"));
                    Assert.Equal(0L, Scalar(conn, "SELECT count(*) FROM sqlite_master WHERE name='sales_project'"));
                    Assert.Equal("移行前の値", Scalar(conn, "SELECT value FROM settings WHERE key='dummy-setting'"));
                }
            }
        }

        [Fact]
        public void Snapshot_includes_committed_WAL_data()
        {
            using (var t = new TempDir())
            {
                var path = Path.Combine(t.Path, "a.db");
                CreateV9(path);
                using (var anchor = Connect(path))
                {
                    Execute(anchor, "PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0; CREATE TABLE wal_dummy (value TEXT); INSERT INTO wal_dummy VALUES ('WAL内の確定値');");
                    Assert.True(new FileInfo(path + "-wal").Length > 0);
                    using (var db = new AnkenDb(path))
                    using (var backup = Connect(db.LastMigrationBackupPath!))
                    {
                        Assert.Equal("WAL内の確定値", Scalar(backup, "SELECT value FROM wal_dummy"));
                        Assert.Equal(9L, Scalar(backup, "PRAGMA user_version"));
                    }
                }
            }
        }

        [Fact]
        public void Migration_error_rolls_back_all_changes_and_can_be_retried_after_repair()
        {
            using (var t = new TempDir())
            {
                var path = Path.Combine(t.Path, "a.db");
                CreateV9(path);
                using (var conn = Connect(path))
                {
                    // 意図的に不整合なv8を用意。途中で追加するresult_reasonだけが既に存在する。
                    foreach (var table in new[] { "anken_supplier", "removed_supplier" })
                        foreach (var column in new[] { "response_status", "promised_date", "decline_reason", "valid_until" })
                            Execute(conn, "ALTER TABLE " + table + " DROP COLUMN " + column);
                    Execute(conn, "PRAGMA user_version=8");
                }
                Assert.Throws<SqliteException>(() => new AnkenDb(path));
                using (var conn = Connect(path))
                {
                    Assert.Equal(8L, Scalar(conn, "PRAGMA user_version"));
                    Assert.Equal(0L, Scalar(conn, "SELECT count(*) FROM pragma_table_info('anken_supplier') WHERE name='response_status'"));
                    Assert.Equal("移行前の値", Scalar(conn, "SELECT value FROM settings WHERE key='dummy-setting'"));
                    Execute(conn, "ALTER TABLE anken DROP COLUMN result_reason");
                }
                Assert.Single(MigrationBackup.List(path));
                using (var db = new AnkenDb(path)) Assert.Single(db.ListAnkens());
                Assert.Equal(2, MigrationBackup.List(path).Count);
                Assert.Empty(Directory.GetFiles(MigrationBackup.DirectoryPath(path), "*.tmp"));
            }
        }

        [Fact]
        public void New_database_needs_no_snapshot_and_future_schema_is_rejected_without_changes()
        {
            using (var t = new TempDir())
            {
                var path = Path.Combine(t.Path, "a.db");
                using (var db = new AnkenDb(path)) Assert.Null(db.LastMigrationBackupPath);
                Assert.Empty(MigrationBackup.List(path));
                using (var conn = Connect(path)) Execute(conn, "PRAGMA user_version=999");
                Assert.Throws<InvalidOperationException>(() => new AnkenDb(path));
                using (var conn = Connect(path)) Assert.Equal(999L, Scalar(conn, "PRAGMA user_version"));
                Assert.Empty(MigrationBackup.List(path));
            }
        }
    }
}
