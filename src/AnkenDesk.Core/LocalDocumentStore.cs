using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;

namespace AnkenDesk.Core
{
    /// <summary>原本と追記型JSON記録を保全する。SQLite・Outlook・AIに依存しない。</summary>
    public sealed partial class LocalDocumentStore
    {
        private readonly DocumentStoreFiles _files;
        public string Root => _files.Root;
        public static IReadOnlyList<string> Categories { get; } = Array.AsReadOnly(new[] { "メール", "図面・仕様書", "見積", "技術", "生産計画", "議事録", "提出資料", "その他" });

        public LocalDocumentStore(string root)
        {
            var full = Path.GetFullPath(root);
            DocumentStoreFiles.CheckAncestors(full);
            if (Directory.Exists(full) && !File.Exists(Path.Combine(full, "保管庫.json")) && Directory.EnumerateFileSystemEntries(full).Any())
                throw new InvalidDataException("既存の資料フォルダを保管庫として流用できません。新しい専用フォルダを指定してください。");
            Directory.CreateDirectory(full);
            _files = new DocumentStoreFiles(full);
            using (_files.Lock())
            {
                if (File.Exists(_files.PathOf("保管庫.json")))
                {
                    var marker = _files.Read<StoreMarker>("保管庫.json");
                    if (marker.Version != 1 || marker.Kind != "AnkenDesk.LocalDocuments") throw new InvalidDataException("未対応の保管庫です。");
                }
                else _files.WriteNew("保管庫.json", new StoreMarker());
                foreach (var directory in new[] { "原本", "受領記録", "保全中", "関連付け記録", "営業案件", "案件索引" }) _files.MakeDirectory(directory);
            }
        }

        /// <summary>保管庫を別の処理（裏のメール追跡など）が使っている間、待つ上限。既定15秒。</summary>
        public static TimeSpan LockWait
        {
            get => DocumentStoreFiles.LockWait;
            set => DocumentStoreFiles.LockWait = value < TimeSpan.Zero ? TimeSpan.Zero : value;
        }

        public DocumentReceipt Receive(string sourcePath, Guid eventId, DateTimeOffset receivedAt, DateTime? documentDate = null, string? dateBasis = null)
        {
            if (eventId == Guid.Empty) throw new ArgumentException("受領イベントIDが空です。");
            var source = Path.GetFullPath(sourcePath);
            var id = eventId.ToString("N");
            using (_files.Lock())
            {
                if (File.Exists(_files.PathOf(ReceiptPath(id))))
                {
                    var existing = ReadReceipt(id);
                    if (!string.Equals(existing.SourcePath, source, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("同じ受領IDを別ファイルへ再利用できません。");
                    VerifyObject(existing);
                    return existing;
                }
                var stage = "保全中/" + id;
                if (Directory.Exists(_files.PathOf(stage)))
                {
                    if (File.Exists(_files.PathOf(stage + "/document.json")))
                    {
                        var pending = ReadDocument(stage + "/document.json");
                        if (pending.Id != id || !string.Equals(pending.SourcePath, source, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException("受領IDが前回の取り込みと一致しません。");
                        return Publish(stage, pending);
                    }
                    // コピーの途中で止まった（アプリの終了・停電など）。同じ元ファイルの続きなら、途中の写しを捨ててコピーし直す。
                    DiscardUnfinishedCopy(stage, id, source);
                }
                // 管理中のデータを再び投入し、無限に取り込むことを防ぐ。
                if (source.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("この保管庫内のファイルは再投入できません。既存の受領記録を関連付けてください。");
                if (!File.Exists(source)) throw new FileNotFoundException("取り込むファイルが見つかりません。", source);
                _files.MakeDirectory(stage);
                _files.WriteNew(stage + "/intent.json", new IntakeIntent
                {
                    Id = id, OriginalName = Path.GetFileName(source), SourcePath = source,
                    ReceivedAt = receivedAt.ToString("O", CultureInfo.InvariantCulture),
                });
                var partial = _files.PathOf(stage + "/data.part");
                using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write))
                { input.CopyTo(output); output.Flush(true); }
                var hash = DocumentStoreFiles.HashFile(partial);
                var date = (documentDate ?? receivedAt.Date).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                var rawName = Path.GetFileName(source);
                var name = date + "　" + Sanitizer.FileName(rawName);
                name = Sanitizer.FitFileName(_files.PathOf("原本/" + hash), name);
                if (!name.StartsWith(date + "　", StringComparison.Ordinal) || !Sanitizer.IsValidName(name)
                    || Path.GetExtension(name) != Path.GetExtension(Sanitizer.FileName(rawName)))
                    throw new InvalidDataException("日付と元の名前を保持できる保存先を指定してください。");
                var receipt = new DocumentReceipt
                {
                    Id = id, Hash = hash, Size = new FileInfo(partial).Length, StoredName = name, OriginalName = rawName,
                    SourcePath = source, DocumentDate = date, DateBasis = documentDate.HasValue ? (dateBasis ?? "本人指定") : "取込日（暫定）",
                    ReceivedAt = receivedAt.ToString("O", CultureInfo.InvariantCulture),
                };
                _files.PathOf(ObjectPath(receipt)); // 長いパスも公開前に拒否する。
                if (Directory.Exists(_files.PathOf("原本/" + hash)))
                {
                    var original = ReadDocument("原本/" + hash + "/document.json");
                    VerifyObject(original);
                    receipt.StoredName = original.StoredName;
                }
                _files.WriteNew(stage + "/document.json", receipt);
                return Publish(stage, receipt);
            }
        }

        public IReadOnlyList<DocumentReceipt> ListReceipts()
        {
            using (_files.Lock()) return ReadReceipts();
        }

        public DocumentReceipt? FindReceipt(Guid id)
        {
            using (_files.Lock())
            {
                var key = id.ToString("N");
                if (!File.Exists(_files.PathOf(ReceiptPath(key)))) return null;
                var receipt = ReadReceipt(key); VerifyObject(receipt); return receipt;
            }
        }

        public string OriginalPath(string receiptId)
        {
            using (_files.Lock())
            {
                var receipt = ReadReceipt(receiptId);
                VerifyObject(receipt);
                return _files.PathOf(ObjectPath(receipt));
            }
        }

        public DocumentRecoveryResult Recover()
        {
            using (_files.Lock())
            {
                var result = new DocumentRecoveryResult();
                foreach (var path in Directory.GetDirectories(_files.PathOf("保全中")))
                {
                    var stage = "保全中/" + Path.GetFileName(path);
                    TryRecover(result, stage, () =>
                    {
                        if (!File.Exists(_files.PathOf(stage + "/document.json")))
                        {
                            var name = File.Exists(_files.PathOf(stage + "/intent.json"))
                                ? _files.Read<IntakeIntent>(stage + "/intent.json").OriginalName : "出典記録なし";
                            throw new InvalidDataException("未完了のコピーを保持しています（" + name + "）。元ファイルから再取り込みしてください。");
                        }
                        var receipt = ReadDocument(stage + "/document.json");
                        if (Path.GetFileName(path) != receipt.Id) throw new InvalidDataException("保全中のIDが一致しません。");
                        var missing = !File.Exists(_files.PathOf(ReceiptPath(receipt.Id)));
                        Publish(stage, receipt);
                        if (missing) result.RecoveredReceipts++;
                    });
                }
                // 原本公開後、受領記録の公開前に中断した場合も原本のmanifestから再構築する。
                foreach (var path in Directory.GetDirectories(_files.PathOf("原本")))
                {
                    var objectDir = "原本/" + Path.GetFileName(path);
                    TryRecover(result, objectDir, () =>
                    {
                        var receipt = ReadDocument(objectDir + "/document.json");
                        if (Path.GetFileName(path) != receipt.Hash) throw new InvalidDataException("原本のハッシュ索引が一致しません。");
                        VerifyObject(receipt);
                        if (!File.Exists(_files.PathOf(ReceiptPath(receipt.Id))))
                        { _files.WriteNew(ReceiptPath(receipt.Id), receipt); result.RecoveredReceipts++; }
                    });
                }
                foreach (var path in Directory.GetFiles(_files.PathOf("受領記録"), "*.json"))
                {
                    var id = Path.GetFileNameWithoutExtension(path);
                    TryRecover(result, id, () => VerifyObject(ReadReceipt(id)));
                }
                TryRecover(result, "相談判断の整合性", ValidateConsultationDecisionBackup);
                foreach (var index in Directory.GetFiles(_files.PathOf("案件索引"), "*.json"))
                {
                    var relative = "案件索引/" + Path.GetFileName(index);
                    TryRecover(result, relative, () => RebuildViews(ReadProject(relative)));
                    TryRecover(result, relative + " / 記憶MD", () => RebuildProjectMemoryViews(ReadProject(relative), ReadProjectMemory(Path.GetFileNameWithoutExtension(index)), DateTimeOffset.Now));
                    TryRecover(result, relative + " / 相談MD", () => RebuildConsultationViews(ReadProject(relative), ReadConsultationRecords()));
                    TryRecover(result, relative + " / 相談判断MD", () => RebuildConsultationDecisionViews(ReadProject(relative), ReadConsultationRecords()));
                }
                return result;
            }
        }

        private DocumentReceipt Publish(string stage, DocumentReceipt receipt)
        {
            Validate(receipt);
            var objectDir = "原本/" + receipt.Hash;
            if (!Directory.Exists(_files.PathOf(objectDir)))
            {
                var partial = _files.PathOf(stage + "/data.part");
                var renamed = _files.PathOf(stage + "/" + receipt.StoredName);
                var candidate = File.Exists(partial) ? partial : renamed;
                VerifyFile(candidate, receipt);
                if (candidate == partial) File.Move(partial, renamed);
                Directory.Move(_files.PathOf(stage), _files.PathOf(objectDir));
            }
            else
            {
                var original = ReadDocument(objectDir + "/document.json");
                if (original.Hash != receipt.Hash || original.Size != receipt.Size || original.StoredName != receipt.StoredName)
                    throw new InvalidDataException("既存原本と受領記録が一致しません。");
                VerifyObject(receipt);
            }
            var receiptPath = ReceiptPath(receipt.Id);
            if (!File.Exists(_files.PathOf(receiptPath))) _files.WriteNew(receiptPath, receipt);
            else
            {
                var existing = ReadReceipt(receipt.Id);
                if (existing.Hash != receipt.Hash || existing.SourcePath != receipt.SourcePath)
                    throw new InvalidDataException("受領記録のIDが衝突しています。");
            }
            if (Directory.Exists(_files.PathOf(stage)))
            {
                // 自分で作った既知のファイルだけを片付ける。未知のファイルは削除しない。
                foreach (var name in new[] { "data.part", "document.json", "intent.json" })
                { var path = _files.PathOf(stage + "/" + name); if (File.Exists(path)) File.Delete(path); }
                if (!Directory.EnumerateFileSystemEntries(_files.PathOf(stage)).Any()) Directory.Delete(_files.PathOf(stage));
            }
            return receipt;
        }

        /// <summary>
        /// 原本の公開前（document.jsonを書く前）に止まった保全中のフォルダを片付ける。
        /// 自分で作る既知のファイル（intent.json・data.part）だけなら消す。出典が別のファイル・未知のファイルがあれば消さずに止める。
        /// </summary>
        private void DiscardUnfinishedCopy(string stage, string id, string source)
        {
            var dir = _files.PathOf(stage);
            var known = new[] { "intent.json", "data.part" };
            if (Directory.EnumerateDirectories(dir).Any()
                || Directory.EnumerateFiles(dir).Any(f => !known.Contains(Path.GetFileName(f), StringComparer.Ordinal)))
                throw new InvalidOperationException("前回のコピーが未完了で、保全中のフォルダに見覚えのないファイルがあります。保全中の内容を確認してください。");
            if (File.Exists(_files.PathOf(stage + "/intent.json")))
            {
                IntakeIntent intent;
                try { intent = _files.Read<IntakeIntent>(stage + "/intent.json"); }
                catch (Exception ex) when (ex is SerializationException || ex is InvalidDataException)
                { intent = new IntakeIntent { Id = id, SourcePath = source }; } // 書きかけで止まった出典記録は、同じIDの続きとして扱う
                if (intent.Id != id || !string.Equals(intent.SourcePath, source, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("受領IDが前回の取り込みと一致しません。");
            }
            foreach (var name in known)
            { var path = _files.PathOf(stage + "/" + name); if (File.Exists(path)) File.Delete(path); }
            Directory.Delete(dir);
        }

        private List<DocumentReceipt> ReadReceipts() => Directory.GetFiles(_files.PathOf("受領記録"), "*.json")
            .Select(path => ReadReceipt(Path.GetFileNameWithoutExtension(path))).OrderByDescending(r => ParseTime(r.ReceivedAt)).ToList();
        private DocumentReceipt ReadReceipt(string id)
        {
            RequireGuid(id);
            var receipt = ReadDocument(ReceiptPath(id));
            if (receipt.Id != id) throw new InvalidDataException("受領IDがファイル名と一致しません。");
            return receipt;
        }
        private DocumentReceipt ReadDocument(string relative)
        { var receipt = _files.Read<DocumentReceipt>(relative); Validate(receipt); return receipt; }
        private void VerifyObject(DocumentReceipt receipt, System.Threading.CancellationToken cancellation = default)
            => VerifyFile(_files.PathOf(ObjectPath(receipt)), receipt, cancellation);
        private static void VerifyFile(string path, DocumentReceipt receipt, System.Threading.CancellationToken cancellation = default)
        {
            if (!File.Exists(path) || new FileInfo(path).Length != receipt.Size || DocumentStoreFiles.HashFile(path, cancellation) != receipt.Hash)
                throw new InvalidDataException("原本が見つからないか、内容が変更されています: " + receipt.Id);
        }
        private static void Validate(DocumentReceipt receipt)
        {
            RequireGuid(receipt.Id);
            if (receipt.Version != 1 || receipt.Size < 0 || receipt.Hash == null || receipt.Hash.Length != 64 || receipt.Hash.Any(c => !"0123456789abcdef".Contains(c)))
                throw new InvalidDataException("原本記録の形式が不正です。");
            DateTime.ParseExact(receipt.DocumentDate, "yyyyMMdd", CultureInfo.InvariantCulture);
            ParseTime(receipt.ReceivedAt);
            if (!Sanitizer.IsValidName(receipt.StoredName) || receipt.StoredName.Length < 10 || receipt.StoredName[8] != '　')
                throw new InvalidDataException("保存ファイル名が不正です。");
            DateTime.ParseExact(receipt.StoredName.Substring(0, 8), "yyyyMMdd", CultureInfo.InvariantCulture);
            if (receipt.OriginalName == null || receipt.SourcePath == null || receipt.DateBasis == null) throw new InvalidDataException("出典情報がありません。");
        }
        private static string ReceiptPath(string id) => "受領記録/" + id + ".json";
        private static string ObjectPath(DocumentReceipt receipt) => "原本/" + receipt.Hash + "/" + receipt.StoredName;
        private static void RequireGuid(string value)
        { if (!Guid.TryParseExact(value, "N", out var id) || id == Guid.Empty || id.ToString("N") != value) throw new InvalidDataException("IDが不正です。"); }
        private static DateTimeOffset ParseTime(string value) => DateTimeOffset.ParseExact(value, "O", CultureInfo.InvariantCulture);
        private static void TryRecover(DocumentRecoveryResult result, string label, Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is SerializationException || ex is FormatException || ex is ArgumentException)
            { result.Issues.Add(label + ": " + ex.Message); }
        }

        [DataContract]
        private sealed class IntakeIntent
        {
            [DataMember(IsRequired = true)] public string Id { get; set; } = "";
            [DataMember(IsRequired = true)] public string OriginalName { get; set; } = "";
            [DataMember(IsRequired = true)] public string SourcePath { get; set; } = "";
            [DataMember(IsRequired = true)] public string ReceivedAt { get; set; } = "";
        }

        [DataContract]
        private sealed class StoreMarker
        {
            [DataMember(IsRequired = true)] public int Version { get; set; } = 1;
            [DataMember(IsRequired = true)] public string Kind { get; set; } = "AnkenDesk.LocalDocuments";
        }
    }
}
