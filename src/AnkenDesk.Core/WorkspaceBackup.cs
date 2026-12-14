using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using Microsoft.Data.Sqlite;

namespace AnkenDesk.Core
{
    [DataContract]
    public sealed class WorkspaceBackupManifest
    {
        [DataMember(IsRequired = true)] public int Version { get; set; } = 1;
        [DataMember(IsRequired = true)] public string CreatedAt { get; set; } = "";
        [DataMember(IsRequired = true)] public long Schema { get; set; }
        [DataMember(IsRequired = true)] public List<WorkspaceBackupEntry> Files { get; set; } = new List<WorkspaceBackupEntry>();
        [DataMember(IsRequired = true)] public List<string> Directories { get; set; } = new List<string>();
    }
    [DataContract]
    public sealed class WorkspaceBackupEntry
    {
        [DataMember(IsRequired = true)] public string Path { get; set; } = "";
        [DataMember(IsRequired = true)] public string Hash { get; set; } = "";
        [DataMember(IsRequired = true)] public long Size { get; set; }
        [DataMember(IsRequired = true)] public long LastWriteUtcTicks { get; set; }
    }
    public sealed class WorkspaceRestoreResult
    {
        public string Root { get; internal set; } = "";
        public string DataDirectory => System.IO.Path.Combine(Root, "data");
        public string Workspace => System.IO.Path.Combine(Root, "workspace");
    }
    /// <summary>現在のデータに上書きしない、一式コピーと検証・別フォルダ復元。</summary>
    public static class WorkspaceBackup
    {
        public const string ManifestName = "backup.json";
        public const int MaximumFiles = 100000;
        private const int MaximumManifestBytes = 64 * 1024 * 1024;

        public static string Create(string dbPath, string workspace, string staging, string destinationParent, DateTimeOffset now)
        {
            dbPath = ExistingFile(dbPath); workspace = ExistingDirectory(workspace);
            staging = Full(staging); var destination = ExistingDirectory(destinationParent);
            RequireSeparate(destination, workspace); RequireSeparate(destination, Path.GetDirectoryName(dbPath)!); RequireSeparate(destination, staging);
            RequireSeparate(workspace, Path.GetDirectoryName(dbPath)!); RequireSeparate(workspace, staging);
            var name = "anken-full-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            var target = SafePath(destination, name); var temporary = SafePath(destination, ".partial-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporary);
            // 使用中の保管庫を拒否。DBは書込み開始前のIMMEDIATEロックで取得位置等を固定する。
            var documentRoot = Path.Combine(workspace, "_案件デスク資料");
            try
            {
                using (var documentLock = Directory.Exists(documentRoot) ? LockDocuments(documentRoot) : null)
                using (var gate = Connect(dbPath, SqliteOpenMode.ReadWrite))
                using (var transaction = gate.BeginTransaction(deferred: false))
                {
                    string? configured;
                    using (var cmd = gate.CreateCommand()) { cmd.Transaction = transaction; cmd.CommandText = "SELECT value FROM settings WHERE key='workspace_root'"; configured = cmd.ExecuteScalar() as string; }
                    if (configured == null || !Full(configured).Equals(workspace, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("DBの保存ルートと指定フォルダが一致しません。設定を保存してから再実行してください。");
                    var manifest = new WorkspaceBackupManifest { CreatedAt = now.ToString("O", CultureInfo.InvariantCulture), Schema = Scalar(gate, transaction, "PRAGMA user_version") };
                    CheckSchema(manifest.Schema);
                    var roots = new List<(string Source, string Prefix)> { (workspace, "workspace") };
                    if (Directory.Exists(staging)) { DocumentStoreFiles.CheckAncestors(staging); roots.Add((staging, "data/mail-staging")); }
                    var before = Inventory(roots);
                    Directory.CreateDirectory(SafePath(temporary, "data"));
                    var databaseCopy = SafePath(temporary, "data/anken.db");
                    using (var source = Connect(dbPath, SqliteOpenMode.ReadOnly))
                    using (var copy = Connect(databaseCopy, SqliteOpenMode.ReadWriteCreate)) { source.BackupDatabase(copy); CheckDatabase(copy, manifest.Schema); }
                    using (var flush = new FileStream(databaseCopy, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) flush.Flush(true);
                    manifest.Files.Add(Entry(temporary, "data/anken.db"));
                    foreach (var directory in before.Directories) Directory.CreateDirectory(SafePath(temporary, directory));
                    manifest.Directories.Add("data"); manifest.Directories.AddRange(before.Directories);
                    foreach (var file in before.Files)
                    {
                        var output = SafePath(temporary, file.Relative);
                        CopyDurable(file.Source, output); var entry = Entry(temporary, file.Relative);
                        if (entry.Size != file.Size || entry.Hash != file.Hash || entry.LastWriteUtcTicks != file.ModifiedTicks) throw new IOException("コピー中にファイルが変更されました: " + file.Relative);
                        manifest.Files.Add(entry);
                    }
                    if (!roots.Any(r => r.Prefix == "data/mail-staging") && Directory.Exists(staging)) throw new IOException("保存中にメールの一時保全領域が作られました。再実行してください。");
                    var after = Inventory(roots);
                    if (!before.Equivalent(after)) throw new IOException("保存中にフォルダの内容が変更されました。他の操作を止めて再実行してください。");
                    WriteManifest(temporary, manifest);
                    Verify(temporary);
                    Directory.Move(temporary, target);
                }
                return target;
            }
            catch
            {
                // 作成途中を完成品として公開しない。元データ・完成済み控えは消さない。
                try { if (Directory.Exists(temporary)) Directory.Delete(temporary, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw;
            }
        }

        public static WorkspaceBackupManifest Verify(string package)
        {
            package = ExistingDirectory(package);
            var path = SafePath(package, ManifestName);
            if (!File.Exists(path) || new FileInfo(path).Length > MaximumManifestBytes) throw new InvalidDataException("バックアップの目録がないか、大きすぎます。");
            WorkspaceBackupManifest manifest;
            using (var stream = File.OpenRead(path)) manifest = (WorkspaceBackupManifest)Serializer().ReadObject(stream)!;
            if (manifest == null || manifest.Version != 1 || manifest.Files == null || manifest.Directories == null
                || manifest.Files.Count == 0 || manifest.Files.Count > MaximumFiles || manifest.Directories.Count > MaximumFiles
                || !DateTimeOffset.TryParseExact(manifest.CreatedAt, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                throw new InvalidDataException("バックアップ目録の形式が不正です。");
            CheckSchema(manifest.Schema);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ManifestName };
            foreach (var file in manifest.Files)
            {
                if (file == null || !Allowed(file.Path) || !names.Add(file.Path) || file.Size < 0 || file.LastWriteUtcTicks < DateTime.MinValue.Ticks || file.LastWriteUtcTicks > DateTime.MaxValue.Ticks || file.Hash == null || file.Hash.Length != 64
                    || file.Hash.Any(c => !((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))) throw new InvalidDataException("ファイル目録が不正です。");
                var actual = Entry(package, file.Path);
                if (actual.Size != file.Size || actual.Hash != file.Hash) throw new InvalidDataException("ファイルの欠落/改変を検出しました: " + file.Path);
            }
            if (!manifest.Files.Any(f => f.Path == "data/anken.db")) throw new InvalidDataException("DBが目録にありません。");
            foreach (var directory in manifest.Directories)
                if (!Allowed(directory) || !names.Add(directory) || !Directory.Exists(SafePath(package, directory))) throw new InvalidDataException("フォルダ目録が不正です。");
            if (!manifest.Directories.Contains("workspace") || !manifest.Directories.Contains("data")) throw new InvalidDataException("復元ルートが不足しています。");
            // 余分なファイル・リンクも拒否。目録にないファイルを復元へ紛れ込ませない。
            var inventory = Inventory(new List<(string, string)> { (package, "") }, false);
            var actualNames = new HashSet<string>(inventory.Files.Select(f => f.Relative).Concat(inventory.Directories), StringComparer.OrdinalIgnoreCase);
            if (!names.SetEquals(actualNames)) throw new InvalidDataException("目録にないファイル/フォルダ、または欠落があります。");
            var receipts = LocalDocumentStore.ValidateBackupSnapshot(Path.Combine(package, "workspace", "_案件デスク資料"));
            using (var db = Connect(SafePath(package, "data/anken.db"), SqliteOpenMode.ReadOnly))
            {
                CheckDatabase(db, manifest.Schema);
                using (var cmd = db.CreateCommand())
                {
                    cmd.CommandText = "SELECT receipt_id FROM tracked_mail_part";
                    using (var reader = cmd.ExecuteReader()) while (reader.Read())
                        if (!receipts.Contains(reader.GetString(0))) throw new InvalidDataException("メール索引が参照する受領記録がありません。");
                }
            }
            return manifest;
        }

        /// <summary>未使用の新規フォルダに復元し、そのコピーだけ保存ルートを書き換える。既存データは触らない。</summary>
        public static WorkspaceRestoreResult Restore(string package, string destinationParent, string newFolderName)
        {
            package = ExistingDirectory(package); var parent = ExistingDirectory(destinationParent);

            if (newFolderName != Sanitizer.FileName(newFolderName) || !Sanitizer.IsValidName(newFolderName) || newFolderName == "." || newFolderName == "..") throw new ArgumentException("新しい復元フォルダ名を指定してください。");
            var target = SafePath(parent, newFolderName); RequireSeparate(package, target);
            if (Directory.Exists(target) || File.Exists(target)) throw new IOException("復元先は既に存在します。新しい名前を指定してください。");
            if (WorkspacePathLimit.Check(Path.Combine(target, "workspace")) != null)
                throw new ArgumentException("復元先の場所が深すぎます。復元したデータで案件フォルダを作れなくなるため、もっと浅い場所を選んでください。\r\n" + Path.Combine(target, "workspace")
                    + "\r\n（" + WorkspacePathLimit.Measure(Path.Combine(target, "workspace")) + "字。上限は" + WorkspacePathLimit.MaxWorkspaceRootLength + "字）");
            var manifest = Verify(package);
            foreach (var file in manifest.Files) SafePath(target, file.Path);
            foreach (var directory in manifest.Directories) SafePath(target, directory);
            var temporary = SafePath(parent, ".restore-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(temporary);
            try
            {
                foreach (var directory in manifest.Directories) Directory.CreateDirectory(SafePath(temporary, directory));
                foreach (var file in manifest.Files)
                {
                    CopyDurable(SafePath(package, file.Path), SafePath(temporary, file.Path));
                    var actual = Entry(temporary, file.Path);
                    if (actual.Size != file.Size || actual.Hash != file.Hash) throw new InvalidDataException("復元中に控えが変更されました: " + file.Path);
                    File.SetLastWriteTimeUtc(SafePath(temporary, file.Path), new DateTime(file.LastWriteUtcTicks, DateTimeKind.Utc));
                }
                using (var db = Connect(SafePath(temporary, "data/anken.db"), SqliteOpenMode.ReadWrite))
                using (var tx = db.BeginTransaction())
                using (var cmd = db.CreateCommand())
                {
                    cmd.Transaction = tx; cmd.CommandText = "UPDATE settings SET value=$root WHERE key='workspace_root'";
                    cmd.Parameters.AddWithValue("$root", SafePath(target, "workspace"));
                    if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("復元DBの保存ルート設定がありません。");
                    tx.Commit(); CheckDatabase(db, manifest.Schema);
                }
                Directory.Move(temporary, target); return new WorkspaceRestoreResult { Root = target };
            }
            catch
            {
                try { if (Directory.Exists(temporary)) Directory.Delete(temporary, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw;
            }
        }

        private static FileStream LockDocuments(string root)
        { DocumentStoreFiles.CheckAncestors(root); if (!File.Exists(SafePath(root, "保管庫.json"))) throw new InvalidDataException("資料保管庫の識別ファイルがありません。"); return new FileStream(SafePath(root, "保管.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        private static string Full(string path)
        {
            var full = Path.GetFullPath(path);
            if (full.Length > (Path.GetPathRoot(full)?.Length ?? 0)) full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            DocumentStoreFiles.CheckAncestors(full); return full;
        }
        private static string ExistingDirectory(string path)
        { path = Full(path); if (!Directory.Exists(path)) throw new DirectoryNotFoundException("フォルダがありません: " + path); return path; }
        private static string ExistingFile(string path)
        { path = Full(path); if (!File.Exists(path)) throw new FileNotFoundException("ファイルがありません。", path); return path; }
        private static bool Inside(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase) || a.StartsWith(b.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        private static void RequireSeparate(string a, string b)
        { if (Inside(a, b) || Inside(b, a)) throw new InvalidDataException("保存元と保存先には、互いに含まれない別フォルダを指定してください。"); }
        private static bool Allowed(string relative) => relative != null && (relative == "workspace" || relative == "data" || relative.StartsWith("workspace/", StringComparison.Ordinal) || relative == "data/anken.db" || relative == "data/mail-staging" || relative.StartsWith("data/mail-staging/", StringComparison.Ordinal));
        private static string SafePath(string root, string relative)
        {
            if (relative == null || relative.Contains('\\')) throw new InvalidDataException("相対パスが不正です。");
            var parts = relative.Split('/');
            if (parts.Any(p => p == "." || p == ".." || p != p.Trim() || !Sanitizer.IsValidName(p))) throw new InvalidDataException("相対パスが不正です。");
            var path = Path.GetFullPath(Path.Combine(root, Path.Combine(parts)));
            if (!Inside(path, root) || path == root || path.Length > Sanitizer.MaxPathLength) throw new InvalidDataException("保存先が範囲外、または長すぎます。");
            DocumentStoreFiles.CheckAncestors(path); return path;
        }
        private static SqliteConnection Connect(string path, SqliteOpenMode mode)
        { var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false, DefaultTimeout = 2 }.ToString()); conn.Open(); return conn; }
        private static long Scalar(SqliteConnection db, SqliteTransaction? transaction, string sql, string? root = null)
        {
            using (var cmd = db.CreateCommand()) { cmd.Transaction = transaction; cmd.CommandText = sql; if (root != null) cmd.Parameters.AddWithValue("$root", root); return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture); }
        }
        // schema 11〜16で作った控えも復元できる（復元先の初回起動で17へ移行する）。作成は起動時に移行済みの17で行う。
        private static void CheckSchema(long version)
        { if (version < 11 || version > 17) throw new InvalidDataException("このバックアップ形式はDB schema 11〜17を対象とします。"); }
        private static void CheckDatabase(SqliteConnection db, long schema)
        {
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "PRAGMA quick_check";
                using (var reader = cmd.ExecuteReader()) { if (!reader.Read() || reader.GetString(0) != "ok" || reader.Read()) throw new InvalidDataException("DB整合性検査に失敗しました。"); }
                cmd.CommandText = "PRAGMA foreign_key_check"; using (var reader = cmd.ExecuteReader()) if (reader.Read()) throw new InvalidDataException("DBの参照整合性が不正です。");
                cmd.CommandText = "PRAGMA user_version"; if (Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) != schema) throw new InvalidDataException("DBの版が目録と一致しません。");
            }
        }
        private static WorkspaceBackupEntry Entry(string root, string relative)
        { var path = SafePath(root, relative); return new WorkspaceBackupEntry { Path = relative, Size = new FileInfo(path).Length, Hash = DocumentStoreFiles.HashFile(path), LastWriteUtcTicks = File.GetLastWriteTimeUtc(path).Ticks }; }
        private static void CopyDurable(string source, string destination)
        {
            DocumentStoreFiles.CheckAncestors(source); DocumentStoreFiles.CheckAncestors(destination);
            var writtenAt = File.GetLastWriteTimeUtc(source);
            using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { input.CopyTo(output); output.Flush(true); }
            File.SetLastWriteTimeUtc(destination, writtenAt);
        }
        private static DataContractJsonSerializer Serializer() => new DataContractJsonSerializer(typeof(WorkspaceBackupManifest), new DataContractJsonSerializerSettings { MaxItemsInObjectGraph = 2000000 });
        private static void WriteManifest(string root, WorkspaceBackupManifest manifest)
        {
            using (var stream = new FileStream(SafePath(root, ManifestName), FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { Serializer().WriteObject(stream, manifest); if (stream.Length > MaximumManifestBytes) throw new InvalidDataException("目録が大きすぎます。"); stream.Flush(true); }
        }
        private sealed class SourceFile
        {
            public string Source = "", Relative = "", Hash = ""; public long Size, ModifiedTicks;
        }
        private sealed class SourceInventory
        {
            public List<SourceFile> Files = new List<SourceFile>(); public List<string> Directories = new List<string>();
            public bool Equivalent(SourceInventory other) => Directories.SequenceEqual(other.Directories, StringComparer.Ordinal)
                && Files.Select(f => f.Relative + ":" + f.Size.ToString(CultureInfo.InvariantCulture) + ":" + f.ModifiedTicks.ToString(CultureInfo.InvariantCulture) + ":" + f.Hash).SequenceEqual(other.Files.Select(f => f.Relative + ":" + f.Size.ToString(CultureInfo.InvariantCulture) + ":" + f.ModifiedTicks.ToString(CultureInfo.InvariantCulture) + ":" + f.Hash), StringComparer.Ordinal);
        }
        private static SourceInventory Inventory(List<(string Source, string Prefix)> roots, bool skipDocumentLock = true)
        {
            var result = new SourceInventory(); var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in roots) Walk(root.Source, root.Prefix);
            result.Files = result.Files.OrderBy(f => f.Relative, StringComparer.Ordinal).ToList(); result.Directories.Sort(StringComparer.Ordinal); return result;
            void Walk(string directory, string relative)
            {
                DocumentStoreFiles.CheckAncestors(directory);
                if (relative.Length > 0) { Add(relative); result.Directories.Add(relative); }
                foreach (var child in Directory.GetFileSystemEntries(directory).OrderBy(p => p, StringComparer.Ordinal))
                {
                    var path = relative.Length == 0 ? Path.GetFileName(child) : relative + "/" + Path.GetFileName(child);
                    if (skipDocumentLock && path == "workspace/_案件デスク資料/保管.lock") continue;
                    SafePath(directory, Path.GetFileName(child));
                    DocumentStoreFiles.CheckAncestors(child);
                    if (Directory.Exists(child)) Walk(child, path);
                    else { Add(path); result.Files.Add(new SourceFile { Source = child, Relative = path, Size = new FileInfo(child).Length, ModifiedTicks = File.GetLastWriteTimeUtc(child).Ticks, Hash = DocumentStoreFiles.HashFile(child) }); }
                }
            }
            void Add(string path) { if (!names.Add(path) || names.Count > MaximumFiles) throw new InvalidDataException("名前の大文字小文字が衝突、または件数上限を超えています。"); }
        }
    }
}
