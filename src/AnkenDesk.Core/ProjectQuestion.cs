using System;

namespace AnkenDesk.Core
{
    /// <summary>確認事項の状態。DBには open / answered / dropped で残す。</summary>
    public enum ProjectQuestionState
    {
        Open,
        Answered,
        Dropped,
    }

    /// <summary>
    /// 営業案件の確認事項（DECISIONS 12の非AI部分、PROJECT_QUESTIONS.md）。相手に確かめることと、その回答。
    /// 記憶の「未解決事項」より軽い、毎日の追いかけ用の記録。schema 19。
    /// </summary>
    public sealed class ProjectQuestion
    {
        public const int MaxQuestion = 1000;
        public const int MaxAskTo = 100;
        public const int MaxAnswer = 4000;

        public long Id { get; internal set; }
        public Guid ProjectId { get; internal set; }

        /// <summary>確かめること。</summary>
        public string Question { get; internal set; } = "";

        /// <summary>誰に確かめるか（相手の名前・部署など。空でもよい）。</summary>
        public string AskTo { get; internal set; } = "";

        /// <summary>回答の期限。無ければnull。</summary>
        public DateTime? DueDate { get; internal set; }

        public string Answer { get; internal set; } = "";

        /// <summary>回答日。回答済みのときだけ値がある。</summary>
        public DateTime? AnsweredOn { get; internal set; }

        public ProjectQuestionState State { get; internal set; }
        public long Revision { get; internal set; }
        public DateTimeOffset CreatedAt { get; internal set; }
        public DateTimeOffset UpdatedAt { get; internal set; }

        /// <summary>案件名（期限切れの一覧で使う）。</summary>
        public string ProjectName { get; internal set; } = "";

        /// <summary>得意先（会社）名。未設定なら空。</summary>
        public string CustomerName { get; internal set; } = "";

        /// <summary>未回答で、回答期限を過ぎている（期限の日は含まない）。</summary>
        public bool IsOverdue(DateTime today) => State == ProjectQuestionState.Open && DueDate.HasValue && DueDate.Value.Date < today.Date;

        /// <summary>期限を過ぎた日数（未回答で期限があるときだけ）。</summary>
        public int? DaysOverdue(DateTime today) => State == ProjectQuestionState.Open && DueDate.HasValue ? (int)(today.Date - DueDate.Value.Date).TotalDays : (int?)null;

        /// <summary>一覧に出す状態。色だけで示さないよう、記号と文字で書く。</summary>
        public string StateText(DateTime today)
        {
            switch (State)
            {
                case ProjectQuestionState.Answered: return "✓ 回答済み";
                case ProjectQuestionState.Dropped: return "－ 不要";
            }
            var days = DaysOverdue(today);
            if (days > 0) return "▲ 未回答 超過" + days + "日";
            if (days == 0) return "● 未回答 本日期限";
            return "○ 未回答";
        }

        public static string Label(ProjectQuestionState state)
            => state == ProjectQuestionState.Answered ? "回答済み" : state == ProjectQuestionState.Dropped ? "不要" : "未回答";

        internal static string Store(ProjectQuestionState state)
            => state == ProjectQuestionState.Answered ? "answered" : state == ProjectQuestionState.Dropped ? "dropped" : "open";

        internal static ProjectQuestionState Parse(string stored)
        {
            switch (stored)
            {
                case "open": return ProjectQuestionState.Open;
                case "answered": return ProjectQuestionState.Answered;
                case "dropped": return ProjectQuestionState.Dropped;
                default: throw new InvalidOperationException("確認事項の状態が読めません：" + stored);
            }
        }
    }

    /// <summary>確認事項の入力。</summary>
    public sealed class ProjectQuestionInput
    {
        public string Question { get; set; } = "";
        public string AskTo { get; set; } = "";
        public DateTime? DueDate { get; set; }
        public string Answer { get; set; } = "";

        /// <summary>回答日。状態が回答済みのときだけ使う（ほかの状態では捨てる）。</summary>
        public DateTime? AnsweredOn { get; set; }

        public ProjectQuestionState State { get; set; } = ProjectQuestionState.Open;
    }
}
