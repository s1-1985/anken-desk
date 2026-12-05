using System.Collections.Generic;
using System.Runtime.Serialization;

namespace AnkenDesk.Core
{
    [DataContract]
    public sealed class DocumentReceipt
    {
        [DataMember(IsRequired = true)] public int Version { get; set; } = 1;
        [DataMember(IsRequired = true)] public string Id { get; set; } = "";
        [DataMember(IsRequired = true)] public string Hash { get; set; } = "";
        [DataMember(IsRequired = true)] public long Size { get; set; }
        [DataMember(IsRequired = true)] public string StoredName { get; set; } = "";
        [DataMember(IsRequired = true)] public string OriginalName { get; set; } = "";
        [DataMember(IsRequired = true)] public string SourcePath { get; set; } = "";
        [DataMember(IsRequired = true)] public string DocumentDate { get; set; } = "";
        [DataMember(IsRequired = true)] public string DateBasis { get; set; } = "";
        [DataMember(IsRequired = true)] public string ReceivedAt { get; set; } = "";
        public string DateDisplay => DocumentDate + "（" + DateBasis + "）";
    }

    [DataContract]
    public sealed class DocumentAssignment
    {
        [DataMember(IsRequired = true)] public int Version { get; set; } = 1;
        [DataMember(IsRequired = true)] public long Sequence { get; set; }
        [DataMember(IsRequired = true)] public string Id { get; set; } = "";
        [DataMember(IsRequired = true)] public string ProjectId { get; set; } = "";
        [DataMember(IsRequired = true)] public string ReceiptId { get; set; } = "";
        [DataMember(IsRequired = true)] public string Hash { get; set; } = "";
        [DataMember(IsRequired = true)] public string Category { get; set; } = "";
        [DataMember(IsRequired = true)] public bool Active { get; set; }
        [DataMember(IsRequired = true)] public string RecordedAt { get; set; } = "";
        [DataMember(IsRequired = true)] public string Reason { get; set; } = "";
    }

    [DataContract]
    public sealed class ProjectStorageManifest
    {
        [DataMember(IsRequired = true)] public int Version { get; set; } = 1;
        [DataMember(IsRequired = true)] public string ProjectId { get; set; } = "";
        [DataMember(IsRequired = true)] public string InitialName { get; set; } = "";
        [DataMember(IsRequired = true)] public string RelativeDirectory { get; set; } = "";
    }

    public sealed class DocumentRecoveryResult
    {
        public int RecoveredReceipts { get; internal set; }
        public List<string> Issues { get; } = new List<string>();
    }
}
