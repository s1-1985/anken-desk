using System;
using System.Collections.Generic;
using System.Linq;

namespace AnkenDesk.Core
{
    /// <summary>期限が過ぎた・近い営業案件（ホームの知らせに使う）。完了した案件と期限の無い案件は出さない。</summary>
    public static class ProjectDeadlines
    {
        /// <summary>ホームで「近い」とみなす日数（品番の回答期限の「3日以内」にそろえる）。</summary>
        public const int SoonDays = 3;

        public static IReadOnlyList<ProjectDeadline> List(IEnumerable<SalesProject> projects, DateTime today, int soonDays = SoonDays)
        {
            var all = projects.ToList();
            var byId = all.ToDictionary(p => p.Id);
            return all
                .Where(p => !p.IsClosed && p.DueDate.HasValue && (p.DueDate.Value.Date - today.Date).TotalDays <= soonDays)
                .Select(p => new ProjectDeadline(p, (int)(p.DueDate!.Value.Date - today.Date).TotalDays, ProjectPaths.PathOf(p.Id, byId)))
                .OrderBy(d => d.DaysLeft)
                .ThenBy(d => d.Path, StringComparer.CurrentCulture)
                .ToList();
        }
    }

    public sealed class ProjectDeadline
    {
        public ProjectDeadline(SalesProject project, int daysLeft, string path)
        {
            Project = project;
            DaysLeft = daysLeft;
            Path = path;
        }

        public SalesProject Project { get; }

        /// <summary>期限までの日数。負は超過、0は今日。</summary>
        public int DaysLeft { get; }

        /// <summary>親からたどった案件名。</summary>
        public string Path { get; }

        public bool IsOverdue => DaysLeft < 0;

        /// <summary>状態の文字（色だけに頼らない）。</summary>
        public string StateText => DaysLeft < 0 ? "▲ 期限超過 " + (-DaysLeft) + "日" : DaysLeft == 0 ? "● 本日期限" : "○ あと" + DaysLeft + "日";
    }
}
