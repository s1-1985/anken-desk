using System;
using System.Collections.Generic;
using System.Linq;

namespace AnkenDesk.Core
{
    /// <summary>
    /// 完了した営業案件の結果の集計と、理由・教訓の一覧（DECISIONS.md 14）。
    /// 対象は、いま完了している案件。結果は最後の完了の記録から取る。完了日（最後の完了の記録の日）で期間を絞る。
    /// schema 13より前に完了していた案件は、記録が無いので「結果の記録なし」として数え、期間を指定したときは外す。
    /// </summary>
    public static class ProjectOutcomeStats
    {
        public const string NoRecord = "結果の記録なし";

        public static ProjectOutcomeReport Compute(IEnumerable<SalesProject> projects, IEnumerable<ProjectEvent> events, DateTime? from, DateTime? to)
        {
            var all = projects.ToList();
            var byId = all.ToDictionary(p => p.Id);
            var latest = events.GroupBy(e => e.ProjectId).ToDictionary(g => g.Key, g => g.OrderByDescending(e => e.Id).First());
            var closed = new List<ClosedProject>();
            foreach (var p in all.Where(p => p.IsClosed))
            {
                latest.TryGetValue(p.Id, out var last);
                var close = last != null && last.IsClose ? last : null;
                if (from.HasValue || to.HasValue)
                {
                    if (close == null) continue;
                    var day = close.At.LocalDateTime.Date;
                    if ((from.HasValue && day < from.Value.Date) || (to.HasValue && day > to.Value.Date)) continue;
                }

                closed.Add(new ClosedProject(p, close, ProjectPaths.PathOf(p.Id, byId)));
            }

            closed = closed.OrderByDescending(c => c.ClosedAt ?? DateTimeOffset.MinValue).ThenBy(c => c.Path, StringComparer.CurrentCulture).ToList();
            return new ProjectOutcomeReport(
                Group(closed, c => c.CustomerLabel),
                Group(closed, c => c.Project.Kind.Length > 0 ? c.Project.Kind : "（種類なし）"),
                Row("合計", closed),
                closed);
        }

        private static IReadOnlyList<ProjectOutcomeRow> Group(IEnumerable<ClosedProject> closed, Func<ClosedProject, string> key)
            => closed.GroupBy(key).Select(g => Row(g.Key, g)).OrderByDescending(r => r.Total).ThenBy(r => r.Label, StringComparer.CurrentCulture).ToList();

        private static ProjectOutcomeRow Row(string label, IEnumerable<ClosedProject> items)
        {
            var list = items.ToList();
            int Count(string outcome) => list.Count(c => c.Outcome == outcome);
            return new ProjectOutcomeRow(label, Count(ProjectOutcomes.Achieved), Count(ProjectOutcomes.NotAchieved), Count(ProjectOutcomes.Dropped),
                Count(ProjectOutcomes.Other), Count(NoRecord));
        }
    }

    public sealed class ProjectOutcomeReport
    {
        public ProjectOutcomeReport(IReadOnlyList<ProjectOutcomeRow> byCustomer, IReadOnlyList<ProjectOutcomeRow> byKind, ProjectOutcomeRow overall, IReadOnlyList<ClosedProject> closed)
        {
            ByCustomer = byCustomer;
            ByKind = byKind;
            Overall = overall;
            Closed = closed;
        }

        public IReadOnlyList<ProjectOutcomeRow> ByCustomer { get; }
        public IReadOnlyList<ProjectOutcomeRow> ByKind { get; }
        public ProjectOutcomeRow Overall { get; }

        /// <summary>完了した案件（完了日の新しい順）。理由・教訓の一覧に使う。</summary>
        public IReadOnlyList<ClosedProject> Closed { get; }
    }

    public sealed class ProjectOutcomeRow
    {
        public ProjectOutcomeRow(string label, int achieved, int notAchieved, int dropped, int other, int noRecord)
        {
            Label = label;
            Achieved = achieved;
            NotAchieved = notAchieved;
            Dropped = dropped;
            Other = other;
            NoRecord = noRecord;
        }

        public string Label { get; }
        public int Achieved { get; }
        public int NotAchieved { get; }
        public int Dropped { get; }
        public int Other { get; }
        public int NoRecord { get; }
        public int Total => Achieved + NotAchieved + Dropped + Other + NoRecord;

        /// <summary>成立率 = 成立 ÷（成立＋不成立）。見送り・中止・その他・記録なしは含めない。分母が0ならnull。</summary>
        public decimal? AchievedRate => Achieved + NotAchieved == 0 ? (decimal?)null : Math.Round(100m * Achieved / (Achieved + NotAchieved), 1);
    }

    public sealed class ClosedProject
    {
        public ClosedProject(SalesProject project, ProjectEvent? close, string path)
        {
            Project = project;
            Close = close;
            Path = path;
        }

        public SalesProject Project { get; }

        /// <summary>最後の完了の記録。schema 13より前に完了した案件はnull。</summary>
        public ProjectEvent? Close { get; }

        public string Path { get; }

        public DateTimeOffset? ClosedAt => Close?.At;

        public string Outcome => Close == null || Close.Outcome.Length == 0 ? ProjectOutcomeStats.NoRecord : Close.Outcome;

        public string Reason => Close?.Reason ?? "";

        public string Lesson => Close?.Lesson ?? "";

        public string CustomerLabel => Project.CustomerId.HasValue && Project.CustomerName.Length > 0 ? Project.CustomerName : "得意先未設定";
    }
}
