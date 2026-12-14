using System;

namespace AnkenDesk.Core
{
    /// <summary>
    /// 案件の目的・戦略・制約（DECISIONS.md 21）。案件名だけで始め、分かった順に書き足していく。
    /// 書き換えたら、変更の履歴に1件ずつ残す。設計は PROJECT_POLICY.md。
    /// </summary>
    public static class ProjectPolicy
    {
        public const string Purpose = "purpose";
        public const string Strategy = "strategy";
        public const string Constraints = "constraints";

        public static string Label(string field)
        {
            switch (field)
            {
                case Purpose: return "目的・メモ";
                case Strategy: return "戦略・方針";
                case Constraints: return "制約・前提";
                default: return field;
            }
        }

        /// <summary>
        /// 保存の前に、変えた理由を本人に尋ねるか。
        /// 戦略・制約を「書き換えた・消した」ときだけ尋ねる。空から書き始めたとき（形成の途中）と、
        /// 目的・メモ（従来からの自由なメモ欄を兼ねる）の変更は尋ねない。どの変更も履歴には残る。
        /// </summary>
        public static bool NeedsReason(string? oldStrategy, string? newStrategy, string? oldConstraints, string? newConstraints)
            => Rewritten(oldStrategy, newStrategy) || Rewritten(oldConstraints, newConstraints);

        private static bool Rewritten(string? before, string? after)
        {
            var b = (before ?? "").Trim();
            return b.Length > 0 && b != (after ?? "").Trim();
        }
    }

    /// <summary>目的・戦略・制約の1回の変更。消さずに残す（新しい順に読む）。</summary>
    public sealed class ProjectPolicyChange
    {
        public long Id { get; internal set; }
        public Guid ProjectId { get; internal set; }

        /// <summary>ProjectPolicy.Purpose / Strategy / Constraints のどれか。</summary>
        public string Field { get; internal set; } = "";
        public string OldText { get; internal set; } = "";
        public string NewText { get; internal set; } = "";

        /// <summary>変えた理由。空は「記入なし」。</summary>
        public string Reason { get; internal set; } = "";
        public DateTimeOffset At { get; internal set; }

        public string FieldLabel => ProjectPolicy.Label(Field);
    }

    internal sealed class ProjectPolicyTexts
    {
        public static readonly ProjectPolicyTexts Empty = new ProjectPolicyTexts("", "", "");

        public ProjectPolicyTexts(string purpose, string strategy, string constraints)
        {
            Purpose = purpose;
            Strategy = strategy;
            Constraints = constraints;
        }

        public string Purpose { get; }
        public string Strategy { get; }
        public string Constraints { get; }

        public ProjectPolicyTexts WithPurpose(string purpose) => new ProjectPolicyTexts(purpose, Strategy, Constraints);
    }
}
