using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace AnkenDesk.Core
{
    public sealed partial class LocalDocumentStore
    {
        public DecisionMemoryDraft CreateDecisionMemoryDraft(Guid projectId, string requestId)
        {
            RequireGuid(requestId);
            using (_files.Lock())
            {
                var snapshot = ReadDecisionSnapshot(projectId, requestId);
                var current = snapshot.Current;
                if (current == null || (current.State != "採用" && current.State != "一部採用"))
                    throw new InvalidOperationException("最新判断が採用または一部採用の相談を選んでください。");
                if (ReadProjectMemory(projectId.ToString("N")).Any(e => e.Id == current.EventId))
                    throw new InvalidOperationException("この判断は記憶へ登録済みです。案件記憶から既存の記録を確認してください。");
                return new DecisionMemoryDraft(projectId, snapshot, DecisionEventHash(current));
            }
        }
        public MemoryWriteResult SaveDecisionMemoryDraft(SalesProject project, DecisionMemoryDraft draft,
            string title, string content, string reason, string validUntil, bool userConfirmed, DateTimeOffset now)
        {
            if (draft == null) throw new ArgumentNullException(nameof(draft));
            if (project == null || project.Id != draft.ProjectId) throw new InvalidOperationException("下書きの保存先案件が一致しません。");
            var input = new ProjectMemoryEntry { Id = draft.EventId, ProjectId = draft.ProjectId.ToString("N"), Kind = "判断・戦略", State = "暫定",
                Title = title, Content = content, Reason = reason, OccurredOn = draft.OccurredOn, ValidUntil = validUntil,
                DecisionSource = draft.Source(), EvidenceNote = "本人の採用判断から作成。相談判断の出典は構造化参照を確認。AI回答は未確認で、資料の事実認定ではない。" };
            return SaveProjectMemory(project, input, 0, userConfirmed, now);
        }
        private static DecisionMemorySource? CopyDecisionSource(DecisionMemorySource? source) => source == null ? null : new DecisionMemorySource
        { Version = source.Version, RequestId = source.RequestId, EventId = source.EventId, Revision = source.Revision,
            ConsultationHash = source.ConsultationHash, DecisionHash = source.DecisionHash };
        private string DecisionEventHash(ConsultationDecision entry) => DocumentStoreFiles.HashFile(_files.PathOf("相談判断/" + entry.RequestId + "/" + DecisionFileName(entry)));
        private static void ValidateDecisionSourceShape(DecisionMemorySource? source)
        {
            if (source == null) return;
            RequireGuid(source.RequestId); RequireGuid(source.EventId);
            if (source.Version != 1 || source.Revision < 1 || source.Revision > 100 || source.ConsultationHash == null || source.ConsultationHash.Length != 64
                || source.ConsultationHash.Any(c => !"0123456789abcdef".Contains(c)) || source.DecisionHash == null || source.DecisionHash.Length != 64
                || source.DecisionHash.Any(c => !"0123456789abcdef".Contains(c))) throw new InvalidDataException("記憶の相談判断参照が不正です。");
        }
        private static bool SameDecisionSource(DecisionMemorySource a, DecisionMemorySource b) => a.Version == b.Version && a.RequestId == b.RequestId
            && a.EventId == b.EventId && a.Revision == b.Revision && a.ConsultationHash == b.ConsultationHash && a.DecisionHash == b.DecisionHash;
        private void ValidateMemoryDecisionReference(ProjectMemoryEntry entry, bool requireLatest)
        {
            var source = entry.DecisionSource; if (source == null) return;
            if (entry.Kind != "判断・戦略" || entry.State == "確定")
                throw new InvalidOperationException("相談判断由来の記憶は「判断・戦略」として保持し、事実や合意の確定に使わないでください。");
            ValidateDecisionSourceShape(source);
            var snapshot = ReadDecisionSnapshot(Guid.ParseExact(entry.ProjectId, "N"), source.RequestId);
            var decision = snapshot.History.SingleOrDefault(e => e.EventId == source.EventId && e.Revision == source.Revision);
            if (decision == null || snapshot.ConsultationHash != source.ConsultationHash || (decision.State != "採用" && decision.State != "一部採用"))
                throw new InvalidDataException("記憶の参照元判断または相談の根拠が一致しません。");
            if (source.DecisionHash != DecisionEventHash(decision)) throw new InvalidDataException("参照元の判断記録が書き換わっています。");
            if (requireLatest && ParseTime(entry.RecordedAt) < ParseTime(decision.RecordedAt))
                throw new InvalidDataException("記憶の保存日時が元の判断より前です。PCの日時を確認してください。");
            if (requireLatest && (snapshot.Current?.EventId != source.EventId || entry.Id != source.EventId || entry.Kind != "判断・戦略" || entry.State != "暫定"
                || entry.OccurredOn != ParseTime(decision.RecordedAt).ToString("yyyyMMdd", CultureInfo.InvariantCulture)))
                throw new InvalidOperationException("採用判断が更新されたか、下書きの種別・状態・出典が変わっています。最新判断から作り直してください。");
        }
        private string MemoryDecisionSourceText(ProjectMemoryEntry entry)
        {
            var source = entry.DecisionSource;
            if (source == null) return "";
            var current = ReadDecisionSnapshot(Guid.ParseExact(entry.ProjectId, "N"), source.RequestId).Current!;
            return "\n相談判断の出典（過去の判断の参照。現在の有効性は判断履歴で再確認）:\n相談ID: " + source.RequestId
                + " / 判断イベントID: " + source.EventId + " / 判断版: " + source.Revision.ToString(CultureInfo.InvariantCulture)
                + "\n相談正本SHA-256: " + source.ConsultationHash + "\n判断正本SHA-256: " + source.DecisionHash
                + "\n最新の判断記録: " + current.State + " / 版 " + current.Revision.ToString(CultureInfo.InvariantCulture)
                + (current.EventId == source.EventId ? "（参照元から更新なし）\n" : "（元判断以降に更新あり。対象範囲を履歴で確認）\n");
        }
    }
}
