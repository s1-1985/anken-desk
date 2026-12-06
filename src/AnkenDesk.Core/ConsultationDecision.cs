using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace AnkenDesk.Core
{
    [DataContract]
    public sealed class ConsultationDecision
    {
        [DataMember(IsRequired = true)] public int Version { get; set; } = 1;
        [DataMember(IsRequired = true)] public string EventId { get; set; } = "";
        [DataMember(IsRequired = true)] public string ProjectId { get; set; } = "";
        [DataMember(IsRequired = true)] public string RequestId { get; set; } = "";
        [DataMember(IsRequired = true)] public string ConsultationHash { get; set; } = "";
        [DataMember(IsRequired = true)] public long Revision { get; set; }
        [DataMember(IsRequired = true)] public string State { get; set; } = "";
        [DataMember(IsRequired = true)] public string Scope { get; set; } = "";
        [DataMember(IsRequired = true)] public string Reason { get; set; } = "";
        [DataMember(IsRequired = true)] public string RecordedAt { get; set; } = "";
        [DataMember(IsRequired = true)] public bool UserConfirmed { get; set; }
    }
    public sealed class ConsultationDecisionSnapshot
    {
        public ProjectConsultationRecord Consultation { get; internal set; } = null!;
        public string ConsultationHash { get; internal set; } = "";
        public IReadOnlyList<ConsultationDecision> History { get; internal set; } = Array.Empty<ConsultationDecision>();
        public ConsultationDecision? Current => History.LastOrDefault();
    }
    public sealed class ConsultationDecisionWriteResult
    {
        public ConsultationDecision Entry { get; internal set; } = null!;
        public string ViewError { get; internal set; } = "";
    }
}
