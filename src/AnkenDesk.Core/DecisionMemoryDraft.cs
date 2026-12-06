using System;
using System.Runtime.Serialization;
using System.Linq;

namespace AnkenDesk.Core
{
    [DataContract]
    public sealed class DecisionMemorySource
    {
        [DataMember(IsRequired = true)] public int Version { get; set; } = 1;
        [DataMember(IsRequired = true)] public string RequestId { get; set; } = "";
        [DataMember(IsRequired = true)] public string EventId { get; set; } = "";
        [DataMember(IsRequired = true)] public long Revision { get; set; }
        [DataMember(IsRequired = true)] public string ConsultationHash { get; set; } = "";
        [DataMember(IsRequired = true)] public string DecisionHash { get; set; } = "";
    }
    /// <summary>保存しない下書き。出典は生成時に固定し、UIからは変更しない。</summary>
    public sealed class DecisionMemoryDraft
    {
        public Guid ProjectId { get; }
        public string RequestId { get; }
        public string EventId { get; }
        public long Revision { get; }
        public string ConsultationHash { get; }
        public string DecisionHash { get; }
        public string Title { get; }
        public string Content { get; }
        public string OccurredOn { get; }
        public string DecisionState { get; }
        public string DecisionRecordedAt { get; }
        internal DecisionMemoryDraft(Guid projectId, ConsultationDecisionSnapshot snapshot, string decisionHash)
        {
            var entry = snapshot.Current!;
            ProjectId = projectId; RequestId = entry.RequestId; EventId = entry.EventId; Revision = entry.Revision;
            DecisionState = entry.State; DecisionRecordedAt = entry.RecordedAt;
            ConsultationHash = snapshot.ConsultationHash; DecisionHash = decisionHash;
            Title = "判断メモ：" + new string(snapshot.Consultation.Title.Select(c => char.IsControl(c) ? ' ' : c).ToArray());
            Content = "本人が「" + entry.State + "」と判断した範囲の暫定記憶。事実確認・相手との正式合意・実行済みを意味しない。\n\n対象・採用範囲:\n"
                + entry.Scope + "\n\n判断理由:\n" + entry.Reason;
            OccurredOn = DateTimeOffset.ParseExact(entry.RecordedAt, "O", System.Globalization.CultureInfo.InvariantCulture)
                .ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        }
        internal DecisionMemorySource Source() => new DecisionMemorySource { RequestId = RequestId, EventId = EventId, Revision = Revision,
            ConsultationHash = ConsultationHash, DecisionHash = DecisionHash };
    }
}
