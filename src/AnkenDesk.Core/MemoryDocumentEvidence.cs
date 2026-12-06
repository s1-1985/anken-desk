using System.Collections.Generic;

namespace AnkenDesk.Core
{
    public sealed class MemoryDocumentEvidence
    {
        public ProjectMemoryEntry Memory { get; internal set; } = null!;
        public IReadOnlyList<MemoryDocumentSource> Documents { get; internal set; } = null!;
    }
    public sealed class MemoryDocumentSource
    {
        public string ReceiptId { get; internal set; } = "";
        public string Hash { get; internal set; } = "";
        public string OriginalName { get; internal set; } = "";
        public string DocumentDate { get; internal set; } = "";
        public string DateBasis { get; internal set; } = "";
        public string ReceivedAt { get; internal set; } = "";
        public long Size { get; internal set; }
        public bool CurrentlyLinked { get; internal set; }
        public string Category { get; internal set; } = "";
        public string LinkStatus => CurrentlyLinked ? "関連あり" : "現在は関連解除済み（過去の根拠）";
    }
}
