using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.Serialization;

namespace AnkenDesk.Core
{
    [DataContract]
    public sealed class ProjectMemoryEntry
    {
        [DataMember(IsRequired = true)] public int Version { get; set; } = 1;
        [DataMember(IsRequired = true)] public string Id { get; set; } = "";
        [DataMember(IsRequired = true)] public string EventId { get; set; } = "";
        [DataMember(IsRequired = true)] public string ProjectId { get; set; } = "";
        [DataMember(IsRequired = true)] public long Sequence { get; set; }
        [DataMember(IsRequired = true)] public long Revision { get; set; }
        [DataMember(IsRequired = true)] public string Kind { get; set; } = "事実";
        [DataMember(IsRequired = true)] public string State { get; set; } = "未確認";
        [DataMember(IsRequired = true)] public string Title { get; set; } = "";
        [DataMember(IsRequired = true)] public string Content { get; set; } = "";
        [DataMember(IsRequired = true)] public string Reason { get; set; } = "";
        [DataMember(IsRequired = true)] public string EvidenceNote { get; set; } = "";
        [DataMember(IsRequired = true)] public string OccurredOn { get; set; } = "";
        [DataMember(IsRequired = true)] public string ValidUntil { get; set; } = "";
        [DataMember(IsRequired = true)] public string RecordedAt { get; set; } = "";
        [DataMember(IsRequired = true)] public List<string> SourceReceiptIds { get; set; } = new List<string>();
        [DataMember(IsRequired = true)] public string ConflictingItemId { get; set; } = "";
        [DataMember(IsRequired = true)] public long ConflictingRevision { get; set; }
        [DataMember(IsRequired = true)] public bool UserConfirmed { get; set; }
        [DataMember(EmitDefaultValue = false)] public DecisionMemorySource? DecisionSource { get; set; }
        public string EffectiveState(DateTimeOffset at) => State == "撤回" || State == "失効" || ValidUntil.Length == 0
            || DateTime.ParseExact(ValidUntil, "yyyyMMdd", CultureInfo.InvariantCulture).Date >= at.Date ? State : "期限切れ（" + State + "）";
    }
    public sealed class MemoryWriteResult
    {
        public ProjectMemoryEntry Entry { get; internal set; } = null!;
        public string ViewError { get; internal set; } = "";
    }
}
