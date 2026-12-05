using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace AnkenDesk.Core
{
    [DataContract]
    public sealed class ClassificationRule
    {
        [DataMember(IsRequired = true)] public int Version { get; set; } = 1;
        [DataMember(IsRequired = true)] public string EventId { get; set; } = "";
        [DataMember(IsRequired = true)] public long Sequence { get; set; }
        [DataMember(IsRequired = true)] public string Id { get; set; } = "";
        [DataMember(IsRequired = true)] public long Revision { get; set; }
        [DataMember(IsRequired = true)] public string Name { get; set; } = "";
        [DataMember(IsRequired = true)] public string ProjectId { get; set; } = "";
        [DataMember(IsRequired = true)] public string Category { get; set; } = "その他";
        [DataMember(IsRequired = true)] public string Words { get; set; } = "";
        [DataMember(IsRequired = true)] public string Extension { get; set; } = "";
        [DataMember(IsRequired = true)] public bool Enabled { get; set; } = true;
        [DataMember(IsRequired = true)] public bool Automatic { get; set; }
        [DataMember(IsRequired = true)] public string Reason { get; set; } = "";
        [DataMember(IsRequired = true)] public string SourceReceiptId { get; set; } = "";
        [DataMember(IsRequired = true)] public string RecordedAt { get; set; } = "";
    }
    public sealed class ClassificationCandidate
    {
        public Guid ProjectId { get; internal set; }
        public string ProjectName { get; internal set; } = "";
        public string Category { get; internal set; } = "";
        public bool Available { get; internal set; }
        public List<ClassificationRule> Rules { get; } = new List<ClassificationRule>();
    }
    public sealed class ClassificationSuggestion
    {
        public string ReceiptId { get; internal set; } = "";
        public string ReviewToken { get; internal set; } = "";
        public bool HasAssignmentHistory { get; internal set; }
        public bool TooManyMatches { get; internal set; }
        public List<ClassificationCandidate> Candidates { get; } = new List<ClassificationCandidate>();
        public bool CanAutomaticallyApply => !HasAssignmentHistory && !TooManyMatches && Candidates.Count == 1
            && Candidates[0].Available && Candidates[0].Rules.TrueForAll(r => r.Automatic);
    }
}
