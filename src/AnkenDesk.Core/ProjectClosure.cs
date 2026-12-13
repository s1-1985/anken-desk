using System;
using System.Collections.Generic;
using System.Linq;

namespace AnkenDesk.Core
{
    /// <summary>営業案件を完了にするときの結果（DECISIONS.md 14）。種類に関係なく同じ選択肢。理由と教訓は自由に書く。</summary>
    public static class ProjectOutcomes
    {
        public const string Achieved = "成立";
        public const string NotAchieved = "不成立";
        public const string Dropped = "見送り・中止";
        public const string Other = "その他";

        public static readonly IReadOnlyList<string> All = new[] { Achieved, NotAchieved, Dropped, Other };

        /// <summary>選ぶときの説明。</summary>
        public static string Describe(string outcome)
        {
            switch (outcome)
            {
                case Achieved: return "成立（受注・合意・解決など、目的を果たした）";
                case NotAchieved: return "不成立（失注・不合意など、目的を果たせなかった）";
                case Dropped: return "見送り・中止（こちらか相手の都合で取りやめた）";
                default: return "その他";
            }
        }

        public static bool IsValid(string outcome) => All.Contains(outcome);
    }

    /// <summary>営業案件の完了・再開の記録。完了と再開のたびに1件ずつ増え、消さない。</summary>
    public sealed class ProjectEvent
    {
        public const string Close = "close";
        public const string Reopen = "reopen";

        public long Id { get; internal set; }
        public Guid ProjectId { get; internal set; }

        /// <summary>close（完了）かreopen（再開）。</summary>
        public string Action { get; internal set; } = "";

        /// <summary>完了の結果（ProjectOutcomes）。再開と、結果を記録せずに完了したとき（保存の「完了」など）は空。</summary>
        public string Outcome { get; internal set; } = "";

        public string Reason { get; internal set; } = "";

        /// <summary>教訓（次に生かすこと）。完了のときだけ。</summary>
        public string Lesson { get; internal set; } = "";

        public DateTimeOffset At { get; internal set; }

        public bool IsClose => Action == Close;

        public string ActionText => IsClose ? "完了" : "再開";

        public string OutcomeText => IsClose ? (Outcome.Length > 0 ? Outcome : "（結果の記録なし）") : "";
    }
}
