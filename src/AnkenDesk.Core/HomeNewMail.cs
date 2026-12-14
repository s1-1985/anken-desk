using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AnkenDesk.Core
{
    /// <summary>ホームの「新着のメール」の1行（営業案件ごと）。</summary>
    public sealed class NewMailGroup
    {
        public Guid ProjectId { get; set; }
        public int Count { get; set; }
        public DateTimeOffset Latest { get; set; }
    }

    /// <summary>
    /// ホームの「新着のメール」（DECISIONS.md 28「新着」の一部。HOME_NEW_MAIL.md）。
    /// 新着＝登録した会話の追跡（今すぐ・起動時・定期）で保存したメールのうち、まだ見ていないもの。
    /// 見た印は、その案件の資料を開いたとき（案件ごと）と「すべて確認済みにする」（全体）で付ける。DBの版は変えず、設定の表に時刻を置く。
    /// </summary>
    public static class HomeNewMail
    {
        public const string SeenAllKey = "home:new_mail_seen_at";
        public const string SeenProjectPrefix = "home:new_mail_seen:";

        /// <summary>
        /// 案件ごとの新着の件数（メール単位。原本と検索用本文は1通として数え、添付は数えない）。新しいものが来た順。
        /// 初めて呼んだとき（全体の印が無いとき）は、今までの分を新着にしないよう印を今に付け、何も返さない。
        /// </summary>
        public static IReadOnlyList<NewMailGroup> Collect(AnkenDb db, LocalDocumentStore store, DateTimeOffset now)
        {
            var seenAll = Parse(db.GetSetting(SeenAllKey));
            if (!seenAll.HasValue)
            {
                db.SetSetting(SeenAllKey, Format(now));
                return Array.Empty<NewMailGroup>();
            }

            var messages = db.ListTrackedMailMessageReceipts();
            if (messages.Count == 0) return Array.Empty<NewMailGroup>();
            var projects = new HashSet<Guid>(db.ListSalesProjects().Select(p => p.Id));
            var received = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
            foreach (var receipt in store.ListReceipts())
            {
                if (!messages.ContainsKey(receipt.Id)) continue;
                DateTimeOffset at;
                if (DateTimeOffset.TryParseExact(receipt.ReceivedAt, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out at) && at > seenAll.Value)
                    received[receipt.Id] = at;
            }
            if (received.Count == 0) return Array.Empty<NewMailGroup>();

            var seenByProject = new Dictionary<Guid, DateTimeOffset>();
            var mailsByProject = new Dictionary<Guid, Dictionary<string, DateTimeOffset>>();
            foreach (var assignment in store.ListAssignments())
            {
                DateTimeOffset at;
                Guid projectId;
                if (!assignment.Active || !received.TryGetValue(assignment.ReceiptId, out at)) continue;
                if (!Guid.TryParse(assignment.ProjectId, out projectId) || !projects.Contains(projectId)) continue;
                DateTimeOffset seen;
                if (!seenByProject.TryGetValue(projectId, out seen))
                {
                    seen = Max(seenAll.Value, Parse(db.GetSetting(SeenProjectPrefix + projectId.ToString("N"))));
                    seenByProject[projectId] = seen;
                }
                if (at <= seen) continue;
                Dictionary<string, DateTimeOffset>? mails;
                if (!mailsByProject.TryGetValue(projectId, out mails)) mailsByProject[projectId] = mails = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
                var key = messages[assignment.ReceiptId];
                DateTimeOffset existing;
                if (!mails.TryGetValue(key, out existing) || at > existing) mails[key] = at;
            }

            return mailsByProject
                .Select(p => new NewMailGroup { ProjectId = p.Key, Count = p.Value.Count, Latest = p.Value.Values.Max() })
                .OrderByDescending(g => g.Latest).ThenBy(g => g.ProjectId)
                .ToList();
        }

        /// <summary>その案件の新着を見た（案件の資料を開いた）。</summary>
        public static void MarkProjectSeen(AnkenDb db, Guid projectId, DateTimeOffset now) => db.SetSetting(SeenProjectPrefix + projectId.ToString("N"), Format(now));

        /// <summary>すべての新着を確認済みにする。</summary>
        public static void MarkAllSeen(AnkenDb db, DateTimeOffset now) => db.SetSetting(SeenAllKey, Format(now));

        /// <summary>ボタンの文字。</summary>
        public static string ButtonText(string projectPath, int count) => projectPath + "（" + count + "通）";

        private static string Format(DateTimeOffset at) => at.ToString("O", CultureInfo.InvariantCulture);

        private static DateTimeOffset? Parse(string? value)
        {
            DateTimeOffset at;
            return DateTimeOffset.TryParseExact(value, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out at) ? at : (DateTimeOffset?)null;
        }

        private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset? b) => b.HasValue && b.Value > a ? b.Value : a;
    }
}
