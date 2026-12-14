using System;
using System.Collections.Generic;
using System.Linq;

namespace AnkenDesk.Core
{
    /// <summary>
    /// 過去の営業案件で記録した理由・教訓を、同じ得意先（会社）か同じ種類の案件で見返すためのもの（DECISIONS.md 14「結果・理由・教訓の再利用」）。
    /// 対象は、理由か教訓が書いてある「完了」の記録。1つの案件を何度も完了・再開したときは、それぞれの完了の記録を出す（その時々の教訓のため）。
    /// 表示中の案件自身の記録は出さない（「完了・再開の履歴」で見られる）。
    /// </summary>
    public static class ProjectLessons
    {
        public const string SameBoth = "同じ得意先・種類";
        public const string SameCustomer = "同じ得意先";
        public const string SameKind = "同じ種類";

        /// <param name="excludeProjectId">表示中の案件（新規ならnull）。</param>
        /// <param name="customerId">表示中の案件の得意先（会社）。未設定ならnullで、得意先では照合しない。</param>
        /// <param name="kind">表示中の案件の種類。空なら種類では照合しない。</param>
        public static IReadOnlyList<ProjectLesson> Related(Guid? excludeProjectId, long? customerId, string kind,
            IEnumerable<SalesProject> projects, IEnumerable<ProjectEvent> events, int max = 100)
        {
            kind = (kind ?? "").Trim();
            var all = projects.ToList();
            var byId = all.ToDictionary(p => p.Id);
            var result = new List<ProjectLesson>();
            foreach (var e in events)
            {
                if (!e.IsClose || (e.Reason.Trim().Length == 0 && e.Lesson.Trim().Length == 0)) continue;
                if (excludeProjectId.HasValue && e.ProjectId == excludeProjectId.Value) continue;
                if (!byId.TryGetValue(e.ProjectId, out var project)) continue;
                var sameCustomer = customerId.HasValue && project.CustomerId == customerId;
                var sameKind = kind.Length > 0 && string.Equals(project.Kind.Trim(), kind, StringComparison.Ordinal);
                if (!sameCustomer && !sameKind) continue;
                var match = sameCustomer && sameKind ? SameBoth : sameCustomer ? SameCustomer : SameKind;
                result.Add(new ProjectLesson(match, project, e, ProjectPaths.PathOf(project.Id, byId)));
            }

            return result
                .OrderBy(l => Rank(l.Match))
                .ThenByDescending(l => l.At)
                .ThenByDescending(l => l.EventId)
                .Take(Math.Max(0, max))
                .ToList();
        }

        /// <summary>相談準備に入れてよい上限（件）。</summary>
        public const int ConsultationMax = 10;

        /// <summary>
        /// 案件別の相談準備に入れる、同じ得意先（会社）の過去の教訓（新しい順、最大10件）。
        /// 外部AIへ渡す文に入るため、ほかの得意先の案件（同じ種類だけで一致したもの）は入れない。得意先が未設定なら空。
        /// </summary>
        public static IReadOnlyList<ProjectLesson> ForConsultation(SalesProject project, IEnumerable<SalesProject> projects, IEnumerable<ProjectEvent> events)
        {
            if (project == null) throw new ArgumentNullException(nameof(project));
            if (!project.CustomerId.HasValue) return new List<ProjectLesson>();
            return Related(project.Id, project.CustomerId, project.Kind, projects, events, int.MaxValue)
                .Where(l => l.CustomerId == project.CustomerId && l.ProjectId != project.Id)
                .OrderByDescending(l => l.At).ThenByDescending(l => l.EventId)
                .Take(ConsultationMax)
                .ToList();
        }

        private static int Rank(string match) => match == SameBoth ? 0 : match == SameCustomer ? 1 : 2;
    }

    /// <summary>過去の営業案件の理由・教訓1件。</summary>
    public sealed class ProjectLesson
    {
        public ProjectLesson(string match, SalesProject project, ProjectEvent closeEvent, string path)
        {
            Match = match;
            ProjectId = project.Id;
            CustomerId = project.CustomerId;
            Path = path;
            CustomerLabel = project.CustomerId.HasValue && project.CustomerName.Length > 0 ? project.CustomerName : "得意先未設定";
            Kind = project.Kind.Length > 0 ? project.Kind : "（種類なし）";
            Outcome = closeEvent.OutcomeText;
            Reason = closeEvent.Reason;
            Lesson = closeEvent.Lesson;
            At = closeEvent.At;
            EventId = closeEvent.Id;
        }

        /// <summary>SameBoth／SameCustomer／SameKind。</summary>
        public string Match { get; }
        public Guid ProjectId { get; }
        public long? CustomerId { get; }
        public string Path { get; }
        public string CustomerLabel { get; }
        public string Kind { get; }
        public string Outcome { get; }
        public string Reason { get; }
        public string Lesson { get; }
        public DateTimeOffset At { get; }
        public long EventId { get; }
    }
}
