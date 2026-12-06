using System;
using System.Linq;

namespace AnkenDesk.Core
{
    public sealed partial class LocalDocumentStore
    {
        public MemoryDecisionEvidence ResolveMemoryDecisionEvidence(Guid projectId, string memoryId, long expectedMemoryRevision)
        {
            RequireGuid(projectId.ToString("N")); RequireGuid(memoryId);
            if (expectedMemoryRevision < 1) throw new ArgumentException("保存済み記憶の版を指定してください。");
            using (_files.Lock())
            {
                var entry = ReadProjectMemory(projectId.ToString("N")).LastOrDefault(e => e.Id == memoryId)
                    ?? throw new InvalidOperationException("この案件に選択した記憶がありません。");
                if (entry.Revision != expectedMemoryRevision) throw new InvalidOperationException("記憶が更新されています。読み直して選び直してください。");
                if (entry.DecisionSource == null) throw new InvalidOperationException("この記憶には相談判断の出典がありません。根拠資料・根拠メモを確認してください。");
                ValidateMemoryDecisionReference(entry, false);
                var source = entry.DecisionSource;
                var snapshot = ReadDecisionSnapshot(projectId, source.RequestId);
                return new MemoryDecisionEvidence { Memory = entry, Consultation = snapshot.Consultation,
                    ReferencedDecision = snapshot.History.Single(e => e.EventId == source.EventId && e.Revision == source.Revision),
                    LatestDecision = snapshot.Current! };
            }
        }
    }
}
