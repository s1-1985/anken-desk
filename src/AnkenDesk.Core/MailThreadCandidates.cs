using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AnkenDesk.Core
{
    /// <summary>登録した会話とは別の会話で、同じ案件のものらしいメール（DECISIONS.md 04）。本人が承認するまで追跡しない。</summary>
    public sealed class MailThreadCandidate
    {
        public const string Pending = "pending";
        public const string Accepted = "accepted";
        public const string Rejected = "rejected";

        public Guid ProjectId { get; internal set; }
        public string StoreId { get; internal set; } = "";
        public string ConversationId { get; internal set; } = "";

        /// <summary>候補になったメールのうち、いちばん新しいものの件名と差出人。</summary>
        public string Subject { get; internal set; } = "";
        public string Sender { get; internal set; } = "";
        public DateTimeOffset LastReceivedAt { get; internal set; }

        /// <summary>承認したときの追跡の開始日（候補を見つけた追跡の開始日）。</summary>
        public DateTimeOffset Since { get; internal set; }

        /// <summary>候補にした理由（件名・品番・差出人）。表示用。</summary>
        public IReadOnlyList<string> Reasons { get; internal set; } = new List<string>();
        public string State { get; internal set; } = Pending;
        public DateTimeOffset FirstSeenAt { get; internal set; }
        public DateTimeOffset? DecidedAt { get; internal set; }

        public static string StateLabel(string state)
            => state == Accepted ? "追跡に追加済み" : state == Rejected ? "候補から外した" : "未確認";
    }

    /// <summary>
    /// 別の会話を候補にするかを、件名・品番・差出人だけで決める（本文は読まない。AIは使わない）。
    /// 件名か品番が合うものだけを候補にする。差出人が同じというだけでは候補にしない（同じ相手のメールは多いため）。
    /// </summary>
    public static class MailThreadMatcher
    {
        public const int MinSubjectLength = 4;
        public const int MinContainedSubjectLength = 6;
        public const int MinPartNumberLength = 4;

        private static readonly string[] Prefixes = { "RE", "FW", "FWD", "返信", "転送", "回覧" };

        /// <summary>返信・転送の印と空白を除き、全角・半角と大文字・小文字をそろえる。</summary>
        public static string NormalizeSubject(string? subject)
        {
            var text = (subject ?? "").Normalize(NormalizationForm.FormKC).Trim();
            bool removed;
            do
            {
                removed = false;
                foreach (var prefix in Prefixes)
                {
                    if (text.Length > prefix.Length && text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        var rest = text.Substring(prefix.Length).TrimStart();
                        // 「RE:」「RE2:」「RE[2]:」の形だけを印とみなす
                        var i = 0;
                        while (i < rest.Length && (char.IsDigit(rest[i]) || rest[i] == '[' || rest[i] == ']')) i++;
                        if (i < rest.Length && rest[i] == ':')
                        {
                            text = rest.Substring(i + 1).TrimStart();
                            removed = true;
                            break;
                        }
                    }
                }
            } while (removed);

            var builder = new StringBuilder(text.Length);
            foreach (var c in text) if (!char.IsWhiteSpace(c)) builder.Append(char.ToUpperInvariant(c));
            return builder.ToString();
        }

        private static string NormalizePart(string? partNumber)
        {
            var builder = new StringBuilder();
            foreach (var c in (partNumber ?? "").Normalize(NormalizationForm.FormKC))
                if (!char.IsWhiteSpace(c) && c != '-' && c != '_') builder.Append(char.ToUpperInvariant(c));
            return builder.ToString();
        }

        /// <summary>候補にする理由。空なら候補にしない。</summary>
        /// <param name="knownSubjects">登録した会話の件名（起点と、その会話のメール）。</param>
        /// <param name="partNumbers">案件の品番（見積のある品番と、品番だけの登録）。</param>
        /// <param name="participants">登録した会話の差出人のアドレス。</param>
        public static IReadOnlyList<string> Reasons(InboundMail mail, IEnumerable<string> knownSubjects,
            IEnumerable<string> partNumbers, IEnumerable<string> participants)
        {
            var reasons = new List<string>();
            var subject = NormalizeSubject(mail.Subject);
            if (subject.Length >= MinSubjectLength)
            {
                var known = knownSubjects.Select(NormalizeSubject).Where(s => s.Length >= MinSubjectLength).Distinct().ToList();
                if (known.Contains(subject)) reasons.Add("件名が同じ");
                else if (known.Any(k => (k.Length >= MinContainedSubjectLength && subject.Contains(k))
                    || (subject.Length >= MinContainedSubjectLength && k.Contains(subject))))
                    reasons.Add("件名が似ている");
            }

            var subjectPart = NormalizePart(mail.Subject);
            foreach (var part in partNumbers.Select(p => (Raw: p.Trim(), Key: NormalizePart(p))).Where(p => p.Key.Length >= MinPartNumberLength)
                .GroupBy(p => p.Key).Select(g => g.First()))
            {
                if (subjectPart.Contains(part.Key)) reasons.Add("件名に品番「" + part.Raw + "」");
            }

            if (reasons.Count == 0) return reasons; // 差出人だけでは候補にしない
            var sender = (mail.SenderAddress ?? "").Trim();
            if (!mail.IsSent && sender.Length > 0 && participants.Any(p => string.Equals(p.Trim(), sender, StringComparison.OrdinalIgnoreCase)))
                reasons.Add("差出人が登録した会話の参加者");
            return reasons;
        }
    }
}
