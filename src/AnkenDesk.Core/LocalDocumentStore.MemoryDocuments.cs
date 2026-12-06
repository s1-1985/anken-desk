using System;
using System.Linq;
using System.Collections.Generic;

namespace AnkenDesk.Core
{
    public sealed partial class LocalDocumentStore
    {
        public MemoryDocumentEvidence ResolveMemoryDocumentEvidence(Guid projectId, string memoryId, long expectedMemoryRevision)
        {
            RequireGuid(projectId.ToString("N")); RequireGuid(memoryId);
            if (expectedMemoryRevision < 1) throw new ArgumentException("保存済み記憶の版を指定してください。");
            using (_files.Lock()) return ReadMemoryDocuments(projectId, memoryId, expectedMemoryRevision);
        }
        private MemoryDocumentEvidence ReadMemoryDocuments(Guid projectId, string memoryId, long revision)
        {
            var entry = ReadProjectMemory(projectId.ToString("N")).LastOrDefault(e => e.Id == memoryId)
                ?? throw new InvalidOperationException("この案件に選択した記憶がありません。");
            if (entry.Revision != revision) throw new InvalidOperationException("記憶が更新されています。読み直して選び直してください。");
            var assignments = entry.SourceReceiptIds.Count == 0 ? new List<DocumentAssignment>() : ReadAssignments();
            var links = CurrentAssignments(assignments);
            var documents = new List<MemoryDocumentSource>();
            foreach (var id in entry.SourceReceiptIds)
            {
                if (!assignments.Any(a => a.ProjectId == entry.ProjectId && a.ReceiptId == id && a.Active))
                    throw new System.IO.InvalidDataException("この案件の根拠資料に関連付けた履歴がありません。");
                var receipt = ReadReceipt(id); VerifyObject(receipt);
                var link = links.SingleOrDefault(a => a.ProjectId == entry.ProjectId && a.ReceiptId == id && a.Active);
                documents.Add(new MemoryDocumentSource { ReceiptId = id, Hash = receipt.Hash, OriginalName = receipt.OriginalName,
                    DocumentDate = receipt.DocumentDate, DateBasis = receipt.DateBasis, ReceivedAt = receipt.ReceivedAt, Size = receipt.Size,
                    CurrentlyLinked = link != null, Category = link?.Category ?? "" });
            }
            return new MemoryDocumentEvidence { Memory = entry, Documents = documents };
        }
        /// <summary>保存場所を表示する直前に、記憶の根拠一覧と原本ハッシュを再検証する。元の取得パスは使用しない。</summary>
        public string ResolveMemoryDocumentOriginalPath(Guid projectId, string memoryId, long expectedMemoryRevision, string receiptId, string expectedHash)
        {
            RequireGuid(projectId.ToString("N")); RequireGuid(memoryId); RequireGuid(receiptId);
            if (expectedMemoryRevision < 1) throw new ArgumentException("保存済み記憶の版を指定してください。");
            using (_files.Lock())
            {
                var evidence = ReadMemoryDocuments(projectId, memoryId, expectedMemoryRevision);
                var source = evidence.Documents.SingleOrDefault(d => d.ReceiptId == receiptId)
                    ?? throw new InvalidOperationException("この保存済み記憶の根拠資料ではありません。");
                if (source.Hash != expectedHash) throw new InvalidOperationException("表示時と根拠資料が一致しません。読み直してください。");
                return _files.PathOf(ObjectPath(ReadReceipt(receiptId)));
            }
        }
    }
}
