using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace AnkenDesk.Core
{
    /// <summary>案件をまたいで記憶を探した1件（DECISIONS 07。読むだけ）。</summary>
    public sealed class MemorySearchHit
    {
        public ProjectMemoryEntry Entry { get; internal set; } = null!;
        public Guid ProjectId { get; internal set; }
        /// <summary>撤回・失効、または有効期限を過ぎたもの。今も有効とみなさない。</summary>
        public bool Inactive { get; internal set; }
        /// <summary>状態を文字と記号で示す（色だけにしない）。</summary>
        public string StateLabel { get; internal set; } = "";
    }

    public sealed class MemorySearchResult
    {
        public IReadOnlyList<MemorySearchHit> Hits { get; internal set; } = Array.Empty<MemorySearchHit>();
        /// <summary>上限で打ち切ったとき true。</summary>
        public bool Truncated { get; internal set; }
        /// <summary>読めなかった案件の記憶（案件ID：理由）。ほかの案件の検索は続ける。</summary>
        public IReadOnlyList<string> Problems { get; internal set; } = Array.Empty<string>();
    }

    public sealed partial class LocalDocumentStore
    {
        public const int MemorySearchMax = 500;

        /// <summary>
        /// 全案件の記憶（各記憶の最新の版）から、空白で区切った語がすべて含まれるものを探す。
        /// 対象は件名・本文・理由・根拠メモ・種類・状態。撤回・失効・期限切れは includeInactive のときだけ含める。
        /// </summary>
        public MemorySearchResult SearchProjectMemory(string query, bool includeInactive, DateTime today)
            => SearchProjectMemory(query, includeInactive, today, null);

        public const int ConsultationMemoryMax = 5;

        public MemorySearchResult SearchConsultationMemory(SalesProject target, IEnumerable<SalesProject> projects, string query, DateTime today)
            => SearchProjectMemory(query, false, today, new HashSet<string>(
                ConsultationMemoryProjects(target, projects).Select(p => p.Id.ToString("N")), StringComparer.Ordinal));

        private static IEnumerable<SalesProject> ConsultationMemoryProjects(SalesProject target, IEnumerable<SalesProject> projects)
            => projects.Where(p => target.CustomerId.HasValue && p.CustomerId == target.CustomerId && p.Id != target.Id);

        private MemorySearchResult SearchProjectMemory(string query, bool includeInactive, DateTime today, HashSet<string>? projectIds)
        {
            var terms = (query ?? "").Split(new[] { ' ', '\t', '　', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (terms.Length == 0 || projectIds?.Count == 0) return new MemorySearchResult();
            var hits = new List<MemorySearchHit>(); var problems = new List<string>();
            using (_files.Lock())
            {
                var root = _files.PathOf("記憶記録");
                if (!Directory.Exists(root)) return new MemorySearchResult();
                foreach (var directory in Directory.GetDirectories(root).OrderBy(d => d, StringComparer.Ordinal))
                {
                    var projectId = Path.GetFileName(directory);
                    if (projectIds != null && !projectIds.Contains(projectId)) continue;
                    List<ProjectMemoryEntry> entries;
                    try { entries = ReadProjectMemory(projectId); }
                    catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is UnauthorizedAccessException
                        || ex is System.Runtime.Serialization.SerializationException || ex is FormatException)
                    { problems.Add(projectId + "：" + ex.Message); continue; }
                    foreach (var entry in entries.GroupBy(e => e.Id).Select(g => g.Last()))
                    {
                        var hit = Classify(entry, today);
                        if (hit.Inactive && !includeInactive) continue;
                        var text = string.Join("\n", entry.Title, entry.Content, entry.Reason, entry.EvidenceNote, entry.Kind, entry.State);
                        if (!terms.All(t => text.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                        hit.ProjectId = Guid.ParseExact(projectId, "N");
                        hits.Add(hit);
                    }
                }
            }
            var ordered = hits.OrderBy(h => h.Inactive).ThenByDescending(h => h.Entry.OccurredOn, StringComparer.Ordinal)
                .ThenBy(h => h.Entry.Title, StringComparer.Ordinal).ThenBy(h => h.Entry.Id, StringComparer.Ordinal).ToList();
            return new MemorySearchResult
            {
                Hits = ordered.Take(MemorySearchMax).ToList(),
                Truncated = ordered.Count > MemorySearchMax,
                Problems = problems,
            };
        }

        private static MemorySearchHit Classify(ProjectMemoryEntry entry, DateTime today)
        {
            if (entry.State == "撤回" || entry.State == "失効") return new MemorySearchHit { Entry = entry, Inactive = true, StateLabel = "× " + entry.State };
            if (entry.ValidUntil.Length > 0 && DateTime.ParseExact(entry.ValidUntil, "yyyyMMdd", CultureInfo.InvariantCulture) < today.Date)
                return new MemorySearchHit { Entry = entry, Inactive = true, StateLabel = "▲ 期限切れ（" + entry.State + "）" };
            return new MemorySearchHit { Entry = entry, StateLabel = (entry.State == "確定" ? "● " : "○ ") + entry.State };
        }
    }
}
