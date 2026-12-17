using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Threading;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    public sealed class WorkspaceBackupTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 5, 22, 0, 0, TimeSpan.FromHours(9));
        private sealed class Fixture : IDisposable
        {
            public TempDir Temp { get; } = new TempDir();
            public string Workspace { get; }
            public string DbPath { get; }
            public string Stage { get; }
            public string Backups { get; }
            public string Restores { get; }
            public AnkenDb Db { get; }
            public LocalDocumentStore Store { get; }
            public SalesProject Project { get; }
            public string ReceiptId { get; }
            public Fixture()
            {
                Workspace = Directory.CreateDirectory(Path.Combine(Temp.Path, "work")).FullName;
                DbPath = Path.Combine(Temp.Path, "app", "anken.db"); Stage = Path.Combine(Temp.Path, "app", "mail-staging");
                Backups = Directory.CreateDirectory(Path.Combine(Temp.Path, "backups")).FullName;
                Restores = Directory.CreateDirectory(Path.Combine(Temp.Path, "restores")).FullName;
                Db = new AnkenDb(DbPath); Db.SetSetting("workspace_root", Workspace); Db.SetSetting("dummy", "設定も保持");
                Project = Db.AddSalesProject("ダミー案件", "技術", "", Now);
                Store = new LocalDocumentStore(Path.Combine(Workspace, "_案件デスク資料"));
                var source = Path.Combine(Temp.Path, "dummy.txt"); File.WriteAllText(source, "ダミー原本");
                var receipt = Store.Receive(source, Guid.NewGuid(), Now); ReceiptId = receipt.Id;
                Store.Assign(receipt.Id, Project, "技術", "ダミー関連", Now);
                Directory.CreateDirectory(Path.Combine(Workspace, "旧分類", "空の案件"));
                File.WriteAllText(Path.Combine(Workspace, "旧分類", "dummy.pdf"), "dummy legacy document");
                File.SetLastWriteTimeUtc(Path.Combine(Workspace, "旧分類", "dummy.pdf"), Now.AddYears(-1).UtcDateTime);
                Directory.CreateDirectory(Stage); File.WriteAllText(Path.Combine(Stage, "incomplete.part"), "保存途中ダミー");
            }
            public string Create() => WorkspaceBackup.Create(DbPath, Workspace, Stage, Backups, Now);
            public void Dispose() { Db.Dispose(); Temp.Dispose(); }
        }
        private static void TamperManifest(string package, Action<WorkspaceBackupManifest> edit)
        {
            var path = Path.Combine(package, WorkspaceBackup.ManifestName); var serializer = new DataContractJsonSerializer(typeof(WorkspaceBackupManifest));
            WorkspaceBackupManifest manifest;
            using (var stream = File.OpenRead(path)) manifest = (WorkspaceBackupManifest)serializer.ReadObject(stream)!;
            edit(manifest); using (var stream = File.Create(path)) serializer.WriteObject(stream, manifest);
        }
        private static object? Scalar(string path, string sql)
        {
            using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
            { connection.Open(); using (var cmd = connection.CreateCommand()) { cmd.CommandText = sql; return cmd.ExecuteScalar(); } }
        }

        private sealed class Checkpoint : IProgress<string>
        {
            private readonly Action<string> _report;
            public Checkpoint(Action<string> report) => _report = report;
            public void Report(string value) => _report(value);
        }

        [Fact]
        public void Cancelling_a_backup_after_copy_keeps_the_original_and_previous_backup()
        {
            using (var f = new Fixture())
            using (var stop = new CancellationTokenSource())
            {
                var previous = f.Create();
                var checkpoint = new Checkpoint(phase =>
                {
                    if (!phase.StartsWith("コピーの間に", StringComparison.Ordinal)) return;
                    var temporary = Assert.Single(Directory.GetDirectories(f.Backups, ".partial-*"));
                    Assert.True(File.Exists(Path.Combine(temporary, "workspace", "旧分類", "dummy.pdf")));
                    stop.Cancel();
                });
                Assert.Throws<OperationCanceledException>(() =>
                    WorkspaceBackup.Create(f.DbPath, f.Workspace, f.Stage, f.Backups, Now, stop.Token, checkpoint));
                Assert.Equal(previous, Assert.Single(Directory.GetDirectories(f.Backups)));
                Assert.Equal("ダミー原本", File.ReadAllText(f.Store.OriginalPath(f.ReceiptId)));
                using (var retry = new CancellationTokenSource())
                {
                    var completed = WorkspaceBackup.Create(f.DbPath, f.Workspace, f.Stage, f.Backups, Now, retry.Token);
                    Assert.Equal(WorkspaceBackup.Verify(previous).Files.Count, WorkspaceBackup.Verify(completed, retry.Token).Files.Count);
                }
            }
        }

        [Fact]
        public void Cancelling_a_restore_before_database_setup_removes_its_incomplete_copy()
        {
            using (var f = new Fixture())
            using (var stop = new CancellationTokenSource())
            {
                var package = f.Create();
                var checkpoint = new Checkpoint(phase =>
                {
                    if (!phase.StartsWith("復元版のDB", StringComparison.Ordinal)) return;
                    var temporary = Assert.Single(Directory.GetDirectories(f.Restores, ".restore-*"));
                    Assert.True(File.Exists(Path.Combine(temporary, "data", "anken.db")));
                    stop.Cancel();
                });
                Assert.Throws<OperationCanceledException>(() => WorkspaceBackup.Restore(package, f.Restores, "new-copy", stop.Token, checkpoint));
                Assert.Empty(Directory.GetFileSystemEntries(f.Restores));
                Assert.Equal(f.Workspace, f.Db.GetSetting("workspace_root"));
                Assert.NotEmpty(WorkspaceBackup.Verify(package).Files);
                Assert.True(Directory.Exists(WorkspaceBackup.Restore(package, f.Restores, "new-copy").Root));
            }
        }

        [Fact]
        public void Verification_can_stop_before_validating_the_document_store()
        {
            using (var f = new Fixture())
            using (var stop = new CancellationTokenSource())
            {
                var package = f.Create();
                var checkpoint = new Checkpoint(phase =>
                {
                    if (phase.StartsWith("資料保管庫とDB", StringComparison.Ordinal)) stop.Cancel();
                });
                Assert.Throws<OperationCanceledException>(() => WorkspaceBackup.Verify(package, stop.Token, checkpoint));
                Assert.NotEmpty(WorkspaceBackup.Verify(package).Files);
            }
        }

        [Fact]
        public void Roundtrip_keeps_legacy_files_empty_directories_originals_assignments_settings_and_staging()
        {
            using (var f = new Fixture())
            {
                var package = f.Create(); var manifest = WorkspaceBackup.Verify(package); Assert.Equal(19, manifest.Schema);
                Assert.Contains(manifest.Files, e => e.Path == "workspace/旧分類/dummy.pdf");
                Assert.Contains(manifest.Files, e => e.Path == "data/mail-staging/incomplete.part");
                Assert.DoesNotContain(manifest.Files, e => e.Path.EndsWith("保管.lock"));
                var result = WorkspaceBackup.Restore(package, f.Restores, "new-copy");
                using (var db = new AnkenDb(Path.Combine(result.DataDirectory, "anken.db")))
                {
                    Assert.Equal("設定も保持", db.GetSetting("dummy")); Assert.Equal(result.Workspace, db.GetSetting("workspace_root"));
                    Assert.Equal(f.Project.Id, db.ListSalesProjects().Single().Id);
                }
                var restored = new LocalDocumentStore(Path.Combine(result.Workspace, "_案件デスク資料"));
                Assert.Equal("ダミー原本", File.ReadAllText(restored.OriginalPath(f.ReceiptId))); Assert.Single(restored.ListAssignments());
                Assert.True(Directory.Exists(Path.Combine(result.Workspace, "旧分類", "空の案件")));
                Assert.Equal(Now.AddYears(-1).UtcDateTime, File.GetLastWriteTimeUtc(Path.Combine(result.Workspace, "旧分類", "dummy.pdf")));
                Assert.Equal("保存途中ダミー", File.ReadAllText(Path.Combine(result.DataDirectory, "mail-staging", "incomplete.part")));
                Assert.Equal(f.Workspace, f.Db.GetSetting("workspace_root")); Assert.Equal("ダミー原本", File.ReadAllText(f.Store.OriginalPath(f.ReceiptId)));
                Assert.Equal(f.Workspace, Scalar(Path.Combine(package, "data", "anken.db"), "SELECT value FROM settings WHERE key='workspace_root'"));
                Assert.Equal(result.DataDirectory, DataDirectoryArguments.Resolve(new[] { "--data-dir", result.DataDirectory }, "unused"));
                Assert.Empty(Directory.GetDirectories(f.Restores, ".restore-*"));
            }
        }
        [Fact]
        public void Snapshot_includes_committed_wal_data_without_copying_live_wal_files()
        {
            using (var f = new Fixture())
            using (var conn = new SqliteConnection("Data Source=" + f.DbPath + ";Pooling=False"))
            {
                conn.Open(); using (var cmd = conn.CreateCommand())
                { cmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0; CREATE TABLE dummy_wal(value TEXT); INSERT INTO dummy_wal VALUES('committed')"; cmd.ExecuteNonQuery(); }
                Assert.True(new FileInfo(f.DbPath + "-wal").Length > 0);
                var package = f.Create(); Assert.Equal("committed", Scalar(Path.Combine(package, "data", "anken.db"), "SELECT value FROM dummy_wal"));
                Assert.DoesNotContain(WorkspaceBackup.Verify(package).Files, e => e.Path.EndsWith("-wal") || e.Path.EndsWith("-shm"));
            }
        }
        [Theory]
        [InlineData("change")]
        [InlineData("remove")]
        [InlineData("extra")]
        public void Modified_missing_or_extra_package_files_are_rejected_before_restore(string action)
        {
            using (var f = new Fixture())
            {
                var package = f.Create(); var path = Path.Combine(package, "workspace", "旧分類", "dummy.pdf");
                if (action == "change") File.WriteAllText(path, "tampered");
                else if (action == "remove") File.Delete(path);
                else File.WriteAllText(Path.Combine(package, "unlisted.txt"), "unexpected");
                if (action == "remove") Assert.Throws<FileNotFoundException>(() => WorkspaceBackup.Restore(package, f.Restores, "refused"));
                else Assert.Throws<InvalidDataException>(() => WorkspaceBackup.Restore(package, f.Restores, "refused"));
                Assert.False(Directory.Exists(Path.Combine(f.Restores, "refused"))); Assert.Equal(f.Workspace, f.Db.GetSetting("workspace_root"));
            }
        }
        [Theory]
        [InlineData("../outside.txt")]
        [InlineData("workspace/../../outside.txt")]
        [InlineData("workspace/C:evil.txt")]
        [InlineData("workspace/CON.txt")]
        [InlineData("workspace\\escape.txt")]
        [InlineData("workspace/ padded.txt")]
        public void Unsafe_manifest_paths_cannot_escape_or_alias_windows_names(string path)
        {
            using (var f = new Fixture())
            {
                var package = f.Create(); TamperManifest(package, m => m.Files[0].Path = path);
                Assert.Throws<InvalidDataException>(() => WorkspaceBackup.Restore(package, f.Restores, "refused"));
                Assert.Empty(Directory.GetFileSystemEntries(f.Restores));
            }
        }
        [Fact]
        public void Case_collisions_duplicate_paths_unknown_versions_and_wrong_db_schema_are_rejected()
        {
            using (var f = new Fixture())
            {
                var package = f.Create(); TamperManifest(package, m => m.Files.Add(m.Files[0])); Assert.Throws<InvalidDataException>(() => WorkspaceBackup.Verify(package));
                package = f.Create(); TamperManifest(package, m => m.Version = 99); Assert.Throws<InvalidDataException>(() => WorkspaceBackup.Verify(package));
                package = f.Create(); TamperManifest(package, m => m.Schema = 99); Assert.Throws<InvalidDataException>(() => WorkspaceBackup.Verify(package));
                File.WriteAllText(Path.Combine(f.Workspace, "CASE.txt"), "first"); File.WriteAllText(Path.Combine(f.Workspace, "case.txt"), "second");
                if (Directory.GetFiles(f.Workspace).Length >= 2) Assert.Throws<InvalidDataException>(() => f.Create()); // 大文字小文字を区別する検証環境のみ
            }
        }
        [Fact]
        public void Destination_nesting_and_existing_restore_folder_are_never_overwritten()
        {
            using (var f = new Fixture())
            {
                Assert.Throws<InvalidDataException>(() => WorkspaceBackup.Create(f.DbPath, f.Workspace, f.Stage, f.Workspace, Now));
                Assert.Throws<InvalidDataException>(() => WorkspaceBackup.Create(f.DbPath, f.Workspace, f.Stage, Path.GetDirectoryName(f.DbPath)!, Now));
                var package = f.Create(); var target = Directory.CreateDirectory(Path.Combine(f.Restores, "existing")).FullName;
                File.WriteAllText(Path.Combine(target, "keep.txt"), "keep");
                Assert.Throws<IOException>(() => WorkspaceBackup.Restore(package, f.Restores, "existing")); Assert.Equal("keep", File.ReadAllText(Path.Combine(target, "keep.txt")));
                Assert.Throws<InvalidDataException>(() => WorkspaceBackup.Restore(package, package, "nested"));
                // 控えと復元フォルダが同じ親の兄弟であれば許可する。
                Assert.True(Directory.Exists(WorkspaceBackup.Restore(package, f.Backups, "sibling").Root));
            }
        }
        [Fact]
        public void Active_store_lock_or_wrong_workspace_aborts_without_publishing_a_partial_package()
        {
            using (var f = new Fixture())
            {
                using (var locked = new FileStream(Path.Combine(f.Workspace, "_案件デスク資料", "保管.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    Assert.Throws<IOException>(() => f.Create());
                Assert.Empty(Directory.GetFileSystemEntries(f.Backups));
                f.Db.SetSetting("workspace_root", "different"); Assert.Throws<InvalidDataException>(() => f.Create()); Assert.Empty(Directory.GetFileSystemEntries(f.Backups));
            }
        }
        [Fact]
        public void Corruption_that_predates_the_backup_is_not_certified_as_a_valid_document_store()
        {
            using (var f = new Fixture())
            {
                File.WriteAllText(f.Store.OriginalPath(f.ReceiptId), "preexisting corruption"); Assert.Throws<InvalidDataException>(() => f.Create());
                Assert.Empty(Directory.GetFileSystemEntries(f.Backups));
            }
        }
        [Fact]
        public void Missing_mail_receipt_is_detected()
        {
            using (var f = new Fixture())
            {
                var key = TrackedMailIdentity.Digest("dummy-mail"); f.Db.PrepareTrackedMail(key, "dummy-fingerprint", "dummy");
                f.Db.RecordTrackedMailPart(key, "msg", Guid.NewGuid().ToString("N"), "dummy.msg");
                Assert.Throws<InvalidDataException>(() => f.Create()); Assert.Empty(Directory.GetFileSystemEntries(f.Backups));
            }
        }
        [Fact]
        public void Missing_staging_and_legacy_only_workspace_are_supported()
        {
            using (var f = new Fixture())
            {
                Directory.Delete(f.Stage, true); Directory.Delete(Path.Combine(f.Workspace, "_案件デスク資料"), true);
                var package = f.Create(); var result = WorkspaceBackup.Restore(package, f.Restores, "legacy");
                Assert.True(File.Exists(Path.Combine(result.Workspace, "旧分類", "dummy.pdf"))); Assert.False(Directory.Exists(Path.Combine(result.DataDirectory, "mail-staging")));
            }
        }
        [Fact]
        public void Verify_never_regenerates_document_views_or_writes_a_store_lock()
        {
            using (var f = new Fixture())
            {
                var package = f.Create(); var before = Directory.GetFiles(package, "*", SearchOption.AllDirectories).OrderBy(p => p).ToArray();
                var manifest = WorkspaceBackup.Verify(package); Assert.Equal(before, Directory.GetFiles(package, "*", SearchOption.AllDirectories).OrderBy(p => p).ToArray());
                Assert.False(File.Exists(Path.Combine(package, "workspace", "_案件デスク資料", "保管.lock")));
                Assert.Equal(manifest.Files.Count + 1, before.Length);
            }
        }
        [Fact]
        public void Reparse_points_in_sources_packages_or_alternate_data_are_rejected()
        {
            using (var f = new Fixture())
            {
                var outside = Directory.CreateDirectory(Path.Combine(f.Temp.Path, "outside")).FullName;
                File.WriteAllText(Path.Combine(outside, "keep.txt"), "outside");
                var link = Path.Combine(f.Workspace, "linked"); Directory.CreateSymbolicLink(link, outside);
                Assert.Throws<InvalidDataException>(() => f.Create()); Assert.Empty(Directory.GetFileSystemEntries(f.Backups));
                Directory.Delete(link); var package = f.Create();
                Directory.CreateSymbolicLink(Path.Combine(package, "workspace", "linked"), outside);
                Assert.Throws<InvalidDataException>(() => WorkspaceBackup.Verify(package));
                Assert.Equal("outside", File.ReadAllText(Path.Combine(outside, "keep.txt")));
                var appLink = Path.Combine(f.Temp.Path, "linked-app"); Directory.CreateSymbolicLink(appLink, Path.GetDirectoryName(f.DbPath)!);
                Assert.Throws<InvalidDataException>(() => DataDirectoryArguments.Resolve(new[] { "--data-dir", appLink }, "unused"));
                Directory.Delete(appLink); Directory.Delete(Path.Combine(package, "workspace", "linked"));
            }
        }
        [Fact]
        public void Schema_or_referential_errors_in_live_db_are_not_published()
        {
            using (var f = new Fixture())
            {
                Scalar(f.DbPath, "PRAGMA user_version=999"); Assert.Throws<InvalidDataException>(() => f.Create()); Assert.Empty(Directory.GetFileSystemEntries(f.Backups));
                Scalar(f.DbPath, "PRAGMA user_version=19");
                Scalar(f.DbPath, "PRAGMA foreign_keys=OFF; INSERT INTO sales_project_anken(anken_id,project_id,linked_at) VALUES(999,'missing','dummy')");
                Assert.Throws<InvalidDataException>(() => f.Create()); Assert.Empty(Directory.GetFileSystemEntries(f.Backups));
            }
        }
        [Theory]
        [InlineData("../bad")]
        [InlineData("CON")]
        [InlineData(" padded")]
        [InlineData(".")]
        public void Unsafe_restore_directory_names_are_rejected(string name)
        {
            using (var f = new Fixture()) Assert.Throws<ArgumentException>(() => WorkspaceBackup.Restore(f.Create(), f.Restores, name));
        }
        [Fact]
        public void Startup_arguments_preserve_default_and_fail_closed_on_missing_or_invalid_alternate_data()
        {
            using (var t = new TempDir())
            {
                var defaultDir = Path.Combine(t.Path, "default"); Assert.Equal(defaultDir, DataDirectoryArguments.Resolve(Array.Empty<string>(), defaultDir));
                Assert.False(Directory.Exists(defaultDir));
                Assert.Throws<ArgumentException>(() => DataDirectoryArguments.Resolve(new[] { "--unknown", t.Path }, defaultDir));
                Assert.Throws<ArgumentException>(() => DataDirectoryArguments.Resolve(new[] { "--data-dir", "relative" }, defaultDir));
                Assert.Throws<ArgumentException>(() => DataDirectoryArguments.Resolve(new[] { "--data-dir", "C:relative" }, defaultDir));
                Assert.Throws<ArgumentException>(() => DataDirectoryArguments.Resolve(new[] { "--data-dir", "\\relative" }, defaultDir));
                Assert.Throws<InvalidDataException>(() => DataDirectoryArguments.Resolve(new[] { "--data-dir", t.Path }, defaultDir));
                Assert.Throws<ArgumentException>(() => DataDirectoryArguments.Resolve(new[] { "--data-dir" }, defaultDir)); Assert.False(Directory.Exists(defaultDir));
            }
        }
    }
}
