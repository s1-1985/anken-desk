using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace AnkenDesk.Core
{
    public sealed partial class LocalDocumentStore
    {
        private LocalDocumentStore(DocumentStoreFiles files) { _files = files; }

        // 完成したバックアップを読取専用で確認する。ロックファイルや派生MDも生成しない。
        internal static HashSet<string> ValidateBackupSnapshot(string root, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            var ids = new HashSet<string>();
            if (!Directory.Exists(root)) return ids;
            var store = new LocalDocumentStore(new DocumentStoreFiles(root));
            var marker = store._files.Read<StoreMarker>("保管庫.json");
            if (marker.Version != 1 || marker.Kind != "AnkenDesk.LocalDocuments") throw new InvalidDataException("保管庫の版が不正です。");
            store.ReadClassificationRules();
            cancellation.ThrowIfCancellationRequested();
            store.ValidateMemoryBackup();
            cancellation.ThrowIfCancellationRequested();
            store.ReadConsultationRecords();
            store.ReadFreeConsultationRecords();
            store.ValidateConsultationDecisionBackup();
            foreach (var receipt in store.ReadReceipts())
            {
                cancellation.ThrowIfCancellationRequested();
                store.VerifyObject(receipt, cancellation);
                ids.Add(receipt.Id);
            }
            foreach (var assignment in store.ReadAssignments())
            {
                cancellation.ThrowIfCancellationRequested();
                store.ReadProject("案件索引/" + assignment.ProjectId + ".json");
            }
            foreach (var path in Directory.GetFiles(store._files.PathOf("案件索引"), "*.json"))
            {
                cancellation.ThrowIfCancellationRequested();
                store.ReadProject("案件索引/" + Path.GetFileName(path));
            }
            return ids;
        }
    }
}
