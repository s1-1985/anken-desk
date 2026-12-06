using System;
using System.Globalization;

namespace AnkenDesk.Core
{
    /// <summary>保存済み記憶から検証して解決した出典。表示専用で、採否や記憶の状態を変更しない。</summary>
    public sealed class MemoryDecisionEvidence
    {
        public ProjectMemoryEntry Memory { get; internal set; } = null!;
        public ProjectConsultationRecord Consultation { get; internal set; } = null!;
        public ConsultationDecision ReferencedDecision { get; internal set; } = null!;
        public ConsultationDecision LatestDecision { get; internal set; } = null!;
        public bool HasLaterDecision => ReferencedDecision.EventId != LatestDecision.EventId;
        public string MemoryText(DateTimeOffset at) => "保存済み記憶: " + Memory.Title + " / 版 " + Memory.Revision
            + "\n種別: " + Memory.Kind + " / 状態: " + Memory.EffectiveState(at)
            + "\n発生日: " + Memory.OccurredOn + " / 記録日時: " + Memory.RecordedAt
            + "\n有効期限: " + (Memory.ValidUntil.Length == 0 ? "未指定" : Memory.ValidUntil)
            + "\n\n本文:\n" + Memory.Content + "\n\n根拠メモ:\n" + Memory.EvidenceNote + "\n\n変更理由:\n" + Memory.Reason;
        public string DecisionText() => (HasLaterDecision ? "元判断以降に更新あり。対象範囲を確認する。記憶を自動変更しない。" : "元判断以降の更新なし。")
            + "\n採否は本人の方針判断であり、事実確認・正式合意・実行済みを意味しない。"
            + "\n\n記憶が参照した当時の判断\n" + Format(ReferencedDecision)
            + "\n\n現在の最新判断記録（この記録の対象範囲についてのみ）\n" + Format(LatestDecision);
        private static string Format(ConsultationDecision e) => e.State + " / 版 " + e.Revision.ToString(CultureInfo.InvariantCulture)
            + " / " + e.RecordedAt + "\n対象・採用範囲:\n" + e.Scope + "\n理由:\n" + e.Reason + "\n判断イベントID: " + e.EventId;
    }
}
