using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;

namespace AnkenDesk.Core
{
    public sealed partial class AnkenDb
    {
        public MailWatch AddMailWatch(Guid projectId, InboundMail anchor, DateTimeOffset since)
        {
            if (string.IsNullOrWhiteSpace(anchor.StoreId) || string.IsNullOrWhiteSpace(anchor.ConversationId))
                throw new ArgumentException("StoreIDとConversationIDを取得できるメールを起点にしてください。");
            var id = Guid.NewGuid();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "INSERT INTO mail_watch(id,project_id,store_id,conversation_id,anchor_subject,since_utc) VALUES($id,$p,$s,$c,$sub,$since) ON CONFLICT(project_id,store_id,conversation_id) DO NOTHING";
                cmd.Parameters.AddWithValue("$id", id.ToString("N")); cmd.Parameters.AddWithValue("$p", projectId.ToString("N"));
                cmd.Parameters.AddWithValue("$s", anchor.StoreId); cmd.Parameters.AddWithValue("$c", anchor.ConversationId);
                cmd.Parameters.AddWithValue("$sub", anchor.Subject); cmd.Parameters.AddWithValue("$since", since.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
                cmd.ExecuteNonQuery();
                cmd.CommandText = "SELECT id FROM mail_watch WHERE project_id=$p AND store_id=$s AND conversation_id=$c";
                id = Guid.Parse((string)cmd.ExecuteScalar()!);
            }
            foreach (var watch in ListMailWatches()) if (watch.Id == id) return watch;
            throw new InvalidOperationException("追跡対象の登録を確認できませんでした。");
        }

        public IReadOnlyList<MailWatch> ListMailWatches()
        {
            var result = new List<MailWatch>();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT id,project_id,store_id,conversation_id,anchor_subject,since_utc,enabled,revision FROM mail_watch ORDER BY id";
                using (var r = cmd.ExecuteReader()) while (r.Read()) result.Add(new MailWatch
                {
                    Id = Guid.Parse(r.GetString(0)), ProjectId = Guid.Parse(r.GetString(1)), StoreId = r.GetString(2), ConversationId = r.GetString(3),
                    AnchorSubject = r.GetString(4), Since = DateTimeOffset.ParseExact(r.GetString(5), "O", CultureInfo.InvariantCulture), Enabled = r.GetInt64(6) != 0, Revision = r.GetInt64(7),
                });
            }
            return result;
        }

        public void SetMailWatchEnabled(Guid id, bool enabled)
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE mail_watch SET enabled=$on,revision=revision+1 WHERE id=$id";
                cmd.Parameters.AddWithValue("$on", enabled ? 1 : 0); cmd.Parameters.AddWithValue("$id", id.ToString("N"));
                if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("追跡対象が見つかりません。");
            }
        }

        public void ResetMailWatchSince(Guid id, DateTimeOffset since)
        {
            using (var conn = Open())
            using (var tx = conn.BeginTransaction())
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.Parameters.AddWithValue("$id", id.ToString("N")); cmd.Parameters.AddWithValue("$since", since.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
                cmd.CommandText = "UPDATE mail_watch SET since_utc=$since,revision=revision+1 WHERE id=$id";
                if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("追跡対象が見つかりません。");
                cmd.CommandText = "DELETE FROM mail_scan_cursor WHERE watch_id=$id"; cmd.ExecuteNonQuery(); tx.Commit();
            }
        }

        public DateTimeOffset? GetMailScanCursor(Guid watchId, string folderId)
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT completed_until FROM mail_scan_cursor WHERE watch_id=$w AND folder_id=$f";
                cmd.Parameters.AddWithValue("$w", watchId.ToString("N")); cmd.Parameters.AddWithValue("$f", folderId);
                var value = cmd.ExecuteScalar() as string;
                return value == null ? (DateTimeOffset?)null : DateTimeOffset.ParseExact(value, "O", CultureInfo.InvariantCulture);
            }
        }

        public bool CompleteMailScan(Guid watchId, string folderId, DateTimeOffset until, long expectedRevision)
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "INSERT INTO mail_scan_cursor(watch_id,folder_id,completed_until) SELECT $w,$f,$at FROM mail_watch WHERE id=$w AND revision=$rev AND enabled=1 ON CONFLICT(watch_id,folder_id) DO UPDATE SET completed_until=excluded.completed_until WHERE completed_until <= excluded.completed_until";
                cmd.Parameters.AddWithValue("$w", watchId.ToString("N")); cmd.Parameters.AddWithValue("$f", folderId);
                cmd.Parameters.AddWithValue("$at", until.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("$rev", expectedRevision); return cmd.ExecuteNonQuery() == 1;
            }
        }

        public bool PrepareTrackedMail(string key, string fingerprint, string subject)
        {
            using (var conn = Open())
            using (var tx = conn.BeginTransaction())
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx; cmd.Parameters.AddWithValue("$k", key);
                cmd.CommandText = "SELECT fingerprint,complete FROM tracked_mail WHERE mail_key=$k";
                using (var r = cmd.ExecuteReader())
                {
                    if (r.Read())
                    {
                        if (r.GetString(0) != fingerprint) throw new InvalidDataException("同じメールIDの内容構成が変更されています。自動上書きを停止しました。");
                        var complete = r.GetInt64(1) != 0; r.Close(); tx.Commit(); return complete;
                    }
                }
                cmd.CommandText = "INSERT INTO tracked_mail(mail_key,fingerprint,subject) VALUES($k,$fp,$s)";
                cmd.Parameters.AddWithValue("$fp", fingerprint); cmd.Parameters.AddWithValue("$s", subject);
                cmd.ExecuteNonQuery(); tx.Commit(); return false;
            }
        }

        public IReadOnlyList<ArchivedMailPart> ListTrackedMailParts(string key)
        {
            var result = new List<ArchivedMailPart>();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT part_key,receipt_id,original_name FROM tracked_mail_part WHERE mail_key=$k ORDER BY part_key";
                cmd.Parameters.AddWithValue("$k", key);
                using (var r = cmd.ExecuteReader()) while (r.Read()) result.Add(new ArchivedMailPart { PartKey = r.GetString(0), ReceiptId = r.GetString(1), OriginalName = r.GetString(2) });
            }
            return result;
        }

        /// <summary>
        /// 追跡で保存したメールの、メールそのもの（原本・検索用本文）の受領IDと、どのメールのものか（mail_key）。
        /// 添付は含めない。ホームの「新着のメール」で、メール単位に数えるために使う（HOME_NEW_MAIL.md）。
        /// </summary>
        public IReadOnlyDictionary<string, string> ListTrackedMailMessageReceipts()
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT receipt_id, mail_key FROM tracked_mail_part WHERE part_key IN ('msg','body')";
                using (var reader = cmd.ExecuteReader())
                    while (reader.Read()) result[reader.GetString(0)] = reader.GetString(1);
            }
            return result;
        }

        public TrackedMailOrigin? FindTrackedMailOrigin(string receiptId)
        {
            if (!Guid.TryParseExact(receiptId, "N", out var id) || id == Guid.Empty)
                throw new ArgumentException("受領IDが不正です。");
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"SELECT m.mail_key, m.subject, m.complete, p.part_key
                    FROM tracked_mail_part p JOIN tracked_mail m ON m.mail_key=p.mail_key
                    WHERE p.receipt_id=$id LIMIT 2";
                cmd.Parameters.AddWithValue("$id", id.ToString("N"));
                using (var reader = cmd.ExecuteReader())
                {
                    if (!reader.Read()) return null;
                    var key = reader.GetString(0);
                    var part = reader.GetString(3);
                    if (TrackedMailIdentity.PartId(key, part) != id)
                        throw new InvalidDataException("追跡メールの索引と受領IDが一致しません。");
                    var kind = part == "msg" ? "メール原本" : part == "body" ? "検索用本文" :
                        part.StartsWith("attachment:", StringComparison.Ordinal) ? "添付資料" : "その他";
                    var origin = new TrackedMailOrigin { MailKey = key, Subject = reader.GetString(1),
                        ArchiveComplete = reader.GetInt64(2) != 0, PartKind = kind };
                    if (reader.Read()) throw new InvalidDataException("受領IDに複数のメール索引があります。");
                    return origin;
                }
            }
        }

        public void RecordTrackedMailPart(string key, string partKey, string receiptId, string originalName)
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "INSERT INTO tracked_mail_part(mail_key,part_key,receipt_id,original_name) VALUES($k,$p,$r,$n) ON CONFLICT(mail_key,part_key) DO NOTHING";
                cmd.Parameters.AddWithValue("$k", key); cmd.Parameters.AddWithValue("$p", partKey); cmd.Parameters.AddWithValue("$r", receiptId); cmd.Parameters.AddWithValue("$n", originalName);
                cmd.ExecuteNonQuery();
            }
        }

        public void MarkTrackedMailComplete(string key)
        {
            using (var conn = Open()) using (var cmd = conn.CreateCommand())
            { cmd.CommandText = "UPDATE tracked_mail SET complete=1 WHERE mail_key=$k"; cmd.Parameters.AddWithValue("$k", key); cmd.ExecuteNonQuery(); }
        }
    }
}
