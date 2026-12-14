using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace AnkenDesk.Core
{
    /// <summary>別の会話の候補（DECISIONS.md 04、MAIL_THREAD_CANDIDATES.md）。schema 17。</summary>
    public sealed partial class AnkenDb
    {
        private const string CandidateColumns = "project_id,store_id,conversation_id,subject,sender,last_received_utc,since_utc,reasons,state,first_seen_utc,decided_utc";

        /// <summary>
        /// 候補を記録する。新しく候補になったらtrue。承認済み・外した会話は変えない（同じ案件で二度と候補にしない）。
        /// 未確認の候補は、より新しいメールが来たら件名・差出人・日時を新しくし、理由を足す。
        /// </summary>
        public bool RecordMailCandidate(Guid projectId, InboundMail mail, DateTimeOffset since, IReadOnlyList<string> reasons, DateTimeOffset now)
        {
            if (string.IsNullOrWhiteSpace(mail.StoreId) || string.IsNullOrWhiteSpace(mail.ConversationId))
                throw new ArgumentException("StoreIDとConversationIDの無いメールは候補にできません。");
            if (reasons.Count == 0) throw new ArgumentException("候補にする理由がありません。");
            var received = new DateTimeOffset(mail.ReceivedAt); // 追跡（MailTrackingEngine）と同じ扱い
            using (var conn = Open())
            using (var tx = conn.BeginTransaction())
            {
                var existing = ReadCandidate(conn, tx, projectId, mail.StoreId, mail.ConversationId);
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.Parameters.AddWithValue("$p", projectId.ToString("N"));
                    cmd.Parameters.AddWithValue("$s", mail.StoreId);
                    cmd.Parameters.AddWithValue("$c", mail.ConversationId);
                    if (existing == null)
                    {
                        cmd.CommandText = "INSERT INTO mail_thread_candidate(" + CandidateColumns + ") VALUES($p,$s,$c,$sub,$from,$at,$since,$why,'pending',$now,'')";
                        cmd.Parameters.AddWithValue("$sub", mail.Subject ?? "");
                        cmd.Parameters.AddWithValue("$from", mail.SenderAddress ?? "");
                        cmd.Parameters.AddWithValue("$at", Utc(received));
                        cmd.Parameters.AddWithValue("$since", Utc(since));
                        cmd.Parameters.AddWithValue("$why", string.Join("\n", reasons));
                        cmd.Parameters.AddWithValue("$now", Utc(now));
                        cmd.ExecuteNonQuery();
                        tx.Commit();
                        return true;
                    }

                    if (existing.State != MailThreadCandidate.Pending) { tx.Commit(); return false; }
                    var merged = existing.Reasons.Concat(reasons).Distinct().ToList();
                    var newer = received > existing.LastReceivedAt;
                    cmd.CommandText = "UPDATE mail_thread_candidate SET reasons=$why"
                        + (newer ? ",subject=$sub,sender=$from,last_received_utc=$at" : "")
                        + " WHERE project_id=$p AND store_id=$s AND conversation_id=$c AND state='pending'";
                    cmd.Parameters.AddWithValue("$why", string.Join("\n", merged));
                    if (newer)
                    {
                        cmd.Parameters.AddWithValue("$sub", mail.Subject ?? "");
                        cmd.Parameters.AddWithValue("$from", mail.SenderAddress ?? "");
                        cmd.Parameters.AddWithValue("$at", Utc(received));
                    }
                    cmd.ExecuteNonQuery();
                }
                tx.Commit();
                return false;
            }
        }

        /// <summary>案件の候補（projectIdがnullなら全案件）。新しいメールの順。外した・承認済みはincludeDecidedのときだけ。</summary>
        public IReadOnlyList<MailThreadCandidate> ListMailCandidates(Guid? projectId, bool includeDecided = false)
        {
            var result = new List<MailThreadCandidate>();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT " + CandidateColumns + " FROM mail_thread_candidate WHERE ($p IS NULL OR project_id=$p)"
                    + (includeDecided ? "" : " AND state='pending'") + " ORDER BY last_received_utc DESC, conversation_id";
                cmd.Parameters.AddWithValue("$p", projectId.HasValue ? (object)projectId.Value.ToString("N") : DBNull.Value);
                using (var r = cmd.ExecuteReader()) while (r.Read()) result.Add(ReadCandidate(r));
            }
            return result;
        }

        /// <summary>候補の会話を、その案件の追跡に加える。開始日は候補を見つけた追跡と同じ。次の追跡で取得する。</summary>
        public MailWatch AcceptMailCandidate(Guid projectId, string storeId, string conversationId, DateTimeOffset now)
        {
            MailThreadCandidate candidate;
            using (var conn = Open())
                candidate = ReadCandidate(conn, null, projectId, storeId, conversationId) ?? throw new InvalidOperationException("候補が見つかりません。");
            if (candidate.State != MailThreadCandidate.Pending) throw new InvalidOperationException("この候補は、既に追跡に加えたか、候補から外しています。");
            var watch = AddMailWatch(projectId, new InboundMail { StoreId = storeId, ConversationId = conversationId, Subject = candidate.Subject }, candidate.Since);
            Decide(projectId, storeId, conversationId, MailThreadCandidate.Pending, MailThreadCandidate.Accepted, now);
            return watch;
        }

        /// <summary>候補から外す。同じ案件では、この会話を二度と候補にしない（「候補に戻す」で戻せる）。</summary>
        public void RejectMailCandidate(Guid projectId, string storeId, string conversationId, DateTimeOffset now)
            => Decide(projectId, storeId, conversationId, MailThreadCandidate.Pending, MailThreadCandidate.Rejected, now);

        /// <summary>外した候補を、未確認の候補に戻す。</summary>
        public void RestoreMailCandidate(Guid projectId, string storeId, string conversationId)
            => Decide(projectId, storeId, conversationId, MailThreadCandidate.Rejected, MailThreadCandidate.Pending, null);

        private void Decide(Guid projectId, string storeId, string conversationId, string from, string to, DateTimeOffset? now)
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE mail_thread_candidate SET state=$to,decided_utc=$at WHERE project_id=$p AND store_id=$s AND conversation_id=$c AND state=$from";
                cmd.Parameters.AddWithValue("$to", to);
                cmd.Parameters.AddWithValue("$from", from);
                cmd.Parameters.AddWithValue("$at", now.HasValue ? Utc(now.Value) : "");
                cmd.Parameters.AddWithValue("$p", projectId.ToString("N"));
                cmd.Parameters.AddWithValue("$s", storeId);
                cmd.Parameters.AddWithValue("$c", conversationId);
                if (cmd.ExecuteNonQuery() != 1)
                    throw new InvalidOperationException(from == MailThreadCandidate.Pending ? "この候補は、既に追跡に加えたか、候補から外しています。" : "この候補は、外した状態ではありません。");
            }
        }

        private static MailThreadCandidate? ReadCandidate(SqliteConnection conn, SqliteTransaction? tx, Guid projectId, string storeId, string conversationId)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "SELECT " + CandidateColumns + " FROM mail_thread_candidate WHERE project_id=$p AND store_id=$s AND conversation_id=$c";
                cmd.Parameters.AddWithValue("$p", projectId.ToString("N"));
                cmd.Parameters.AddWithValue("$s", storeId);
                cmd.Parameters.AddWithValue("$c", conversationId);
                using (var r = cmd.ExecuteReader()) return r.Read() ? ReadCandidate(r) : null;
            }
        }

        private static MailThreadCandidate ReadCandidate(SqliteDataReader r) => new MailThreadCandidate
        {
            ProjectId = Guid.Parse(r.GetString(0)),
            StoreId = r.GetString(1),
            ConversationId = r.GetString(2),
            Subject = r.GetString(3),
            Sender = r.GetString(4),
            LastReceivedAt = ParseUtc(r.GetString(5)),
            Since = ParseUtc(r.GetString(6)),
            Reasons = r.GetString(7).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).ToList(),
            State = r.GetString(8),
            FirstSeenAt = ParseUtc(r.GetString(9)),
            DecidedAt = r.GetString(10).Length == 0 ? (DateTimeOffset?)null : ParseUtc(r.GetString(10)),
        };

        private static string Utc(DateTimeOffset value) => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
        private static DateTimeOffset ParseUtc(string value) => DateTimeOffset.ParseExact(value, "O", CultureInfo.InvariantCulture);
    }
}
