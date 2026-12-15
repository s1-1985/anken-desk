using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace AnkenDesk.Core
{
    /// <summary>共通知識ライブラリ（DECISIONS 27、KNOWLEDGE_LIBRARY.md）。schema 18。</summary>
    public sealed partial class AnkenDb
    {
        private const string KnowledgeSelect =
            "SELECT e.id,r.revision,r.category,r.title,r.body,r.source,r.source_receipt_id,r.valid_until,r.reason,e.created_utc,r.recorded_utc,e.archived "
            + "FROM knowledge_entry e JOIN knowledge_revision r ON r.entry_id=e.id "
            + "AND r.revision=(SELECT MAX(revision) FROM knowledge_revision WHERE entry_id=e.id)";

        public KnowledgeEntry AddKnowledge(KnowledgeInput input, DateTimeOffset now)
        {
            Validate(input, false);
            var id = Guid.NewGuid();
            using (var conn = Open())
            using (var tx = conn.BeginTransaction())
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "INSERT INTO knowledge_entry(id,created_utc,archived) VALUES($id,$now,0)";
                    cmd.Parameters.AddWithValue("$id", id.ToString("N"));
                    cmd.Parameters.AddWithValue("$now", Utc(now));
                    cmd.ExecuteNonQuery();
                }
                InsertKnowledgeRevision(conn, tx, id, 1, input, now);
                tx.Commit();
            }
            return GetKnowledge(id) ?? throw new InvalidOperationException("登録した知識を読み直せませんでした。");
        }

        /// <summary>
        /// 新しい版として直す。前の版は残る。画面で開いた版（expectedRevision）が今の版でなければ、ほかの画面の変更を上書きしないよう拒否する。
        /// 中身が前の版と同じなら、版を増やさない。
        /// </summary>
        public KnowledgeEntry ReviseKnowledge(Guid id, int expectedRevision, KnowledgeInput input, DateTimeOffset now)
        {
            Validate(input, true);
            using (var conn = Open())
            using (var tx = conn.BeginTransaction())
            {
                var current = ReadKnowledge(conn, tx, id) ?? throw new InvalidOperationException("知識が見つかりません。");
                if (current.Revision != expectedRevision)
                    throw new InvalidOperationException("ほかの画面でこの知識が直されています（今の版 " + current.Revision + "）。読み直してから、もう一度直してください。");
                if (current.Category == input.Category && current.Title == input.Title.Trim() && current.Body == Normalize(input.Body)
                    && current.Source == input.Source.Trim() && current.SourceReceiptId == input.SourceReceiptId.Trim()
                    && current.ValidUntil == input.ValidUntil?.Date)
                    return current;
                InsertKnowledgeRevision(conn, tx, id, current.Revision + 1, input, now);
                tx.Commit();
            }
            return GetKnowledge(id)!;
        }

        /// <summary>廃止（使わなくなった）にする、または戻す。消さない。</summary>
        public void SetKnowledgeArchived(Guid id, bool archived)
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE knowledge_entry SET archived=$a WHERE id=$id";
                cmd.Parameters.AddWithValue("$a", archived ? 1 : 0);
                cmd.Parameters.AddWithValue("$id", id.ToString("N"));
                if (cmd.ExecuteNonQuery() == 0) throw new InvalidOperationException("知識が見つかりません。");
            }
        }

        /// <summary>
        /// 相談準備で選んだ共通知識を、選んだときの版のまま取り出す。
        /// 選んだあとに直された・廃止された知識があれば断る（古い内容を外部へ渡さないため）。
        /// </summary>
        public IReadOnlyList<KnowledgeEntry> KnowledgeForConsultation(IReadOnlyDictionary<Guid, int> selected)
        {
            if (selected == null) throw new ArgumentNullException(nameof(selected));
            if (selected.Count > KnowledgeEntry.ConsultationMax)
                throw new ArgumentException("共通知識は" + KnowledgeEntry.ConsultationMax + "件以内で選んでください。");
            var result = new List<KnowledgeEntry>();
            foreach (var pair in selected)
            {
                var entry = GetKnowledge(pair.Key);
                if (entry == null || entry.Archived || entry.Revision != pair.Value)
                    throw new InvalidOperationException("選択した共通知識が直されたか廃止されています。読み直して選び直してください。");
                result.Add(entry);
            }
            return result.OrderBy(e => KnowledgeCategoryOrder(e.Category)).ThenBy(e => e.Title, StringComparer.Ordinal).ToList();
        }

        private static int KnowledgeCategoryOrder(string category)
        {
            for (var i = 0; i < KnowledgeEntry.Categories.Count; i++)
                if (KnowledgeEntry.Categories[i] == category) return i;
            return KnowledgeEntry.Categories.Count;
        }

        public KnowledgeEntry? GetKnowledge(Guid id)
        {
            using (var conn = Open()) return ReadKnowledge(conn, null, id);
        }

        /// <summary>
        /// 今の版の一覧。分類（nullなら全部）と、空白で区切った語（題名・本文・出典のすべてに対し、どの語も含むもの）で絞る。
        /// 並びは、期限切れ・期限が近いものを先に、それ以外は新しく直したものから。
        /// </summary>
        public IReadOnlyList<KnowledgeEntry> ListKnowledge(string? category, string? words, bool includeArchived, DateTime today)
        {
            var list = new List<KnowledgeEntry>();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = KnowledgeSelect;
                using (var reader = cmd.ExecuteReader()) while (reader.Read()) list.Add(ReadKnowledgeRow(reader));
            }
            var terms = (words ?? "").Split(new[] { ' ', '　' }, StringSplitOptions.RemoveEmptyEntries);
            return list.Where(k => includeArchived || !k.Archived)
                .Where(k => string.IsNullOrEmpty(category) || k.Category == category)
                .Where(k => terms.All(t => (k.Title + "\n" + k.Body + "\n" + k.Source).IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderBy(k => k.Archived)
                .ThenByDescending(k => !k.Archived && k.IsExpiringOrExpired(today))
                .ThenBy(k => !k.Archived && k.IsExpiringOrExpired(today) ? k.ValidUntil : null)
                .ThenByDescending(k => k.UpdatedAt)
                .ToList();
        }

        /// <summary>版の履歴（新しい版から）。</summary>
        public IReadOnlyList<KnowledgeEntry> KnowledgeHistory(Guid id)
        {
            var list = new List<KnowledgeEntry>();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT e.id,r.revision,r.category,r.title,r.body,r.source,r.source_receipt_id,r.valid_until,r.reason,e.created_utc,r.recorded_utc,e.archived "
                    + "FROM knowledge_entry e JOIN knowledge_revision r ON r.entry_id=e.id WHERE e.id=$id ORDER BY r.revision DESC";
                cmd.Parameters.AddWithValue("$id", id.ToString("N"));
                using (var reader = cmd.ExecuteReader()) while (reader.Read()) list.Add(ReadKnowledgeRow(reader));
            }
            return list;
        }

        private static KnowledgeEntry? ReadKnowledge(SqliteConnection conn, SqliteTransaction? tx, Guid id)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = KnowledgeSelect + " WHERE e.id=$id";
                cmd.Parameters.AddWithValue("$id", id.ToString("N"));
                using (var reader = cmd.ExecuteReader()) return reader.Read() ? ReadKnowledgeRow(reader) : null;
            }
        }

        private static KnowledgeEntry ReadKnowledgeRow(SqliteDataReader reader) => new KnowledgeEntry
        {
            Id = Guid.ParseExact(reader.GetString(0), "N"),
            Revision = reader.GetInt32(1),
            Category = reader.GetString(2),
            Title = reader.GetString(3),
            Body = reader.GetString(4),
            Source = reader.GetString(5),
            SourceReceiptId = reader.GetString(6),
            ValidUntil = reader.GetString(7).Length == 0 ? (DateTime?)null : DateTime.ParseExact(reader.GetString(7), "yyyy-MM-dd", CultureInfo.InvariantCulture),
            Reason = reader.GetString(8),
            CreatedAt = ParseUtc(reader.GetString(9)),
            UpdatedAt = ParseUtc(reader.GetString(10)),
            Archived = reader.GetInt64(11) != 0,
        };

        private static void InsertKnowledgeRevision(SqliteConnection conn, SqliteTransaction tx, Guid id, int revision, KnowledgeInput input, DateTimeOffset now)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO knowledge_revision(entry_id,revision,category,title,body,source,source_receipt_id,valid_until,reason,recorded_utc) "
                    + "VALUES($id,$rev,$cat,$title,$body,$src,$rid,$until,$why,$now)";
                cmd.Parameters.AddWithValue("$id", id.ToString("N"));
                cmd.Parameters.AddWithValue("$rev", revision);
                cmd.Parameters.AddWithValue("$cat", input.Category);
                cmd.Parameters.AddWithValue("$title", input.Title.Trim());
                cmd.Parameters.AddWithValue("$body", Normalize(input.Body));
                cmd.Parameters.AddWithValue("$src", input.Source.Trim());
                cmd.Parameters.AddWithValue("$rid", input.SourceReceiptId.Trim());
                cmd.Parameters.AddWithValue("$until", input.ValidUntil.HasValue ? input.ValidUntil.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "");
                cmd.Parameters.AddWithValue("$why", (input.Reason ?? "").Trim());
                cmd.Parameters.AddWithValue("$now", Utc(now));
                cmd.ExecuteNonQuery();
            }
        }

        private static string Normalize(string body) => (body ?? "").Replace("\r\n", "\n").TrimEnd();

        private static void Validate(KnowledgeInput input, bool revising)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            if (!KnowledgeEntry.Categories.Contains(input.Category)) throw new ArgumentException("分類を選んでください。");
            var title = (input.Title ?? "").Trim();
            if (title.Length == 0) throw new ArgumentException("題名を入れてください。");
            if (title.Length > KnowledgeEntry.MaxTitle) throw new ArgumentException("題名は" + KnowledgeEntry.MaxTitle + "文字以内にしてください。");
            if ((input.Body ?? "").Length > KnowledgeEntry.MaxBody) throw new ArgumentException("本文は" + KnowledgeEntry.MaxBody + "文字以内にしてください。");
            if ((input.Source ?? "").Length > KnowledgeEntry.MaxSource) throw new ArgumentException("出典は" + KnowledgeEntry.MaxSource + "文字以内にしてください。");
            if ((input.Reason ?? "").Length > KnowledgeEntry.MaxReason) throw new ArgumentException("直した理由は" + KnowledgeEntry.MaxReason + "文字以内にしてください。");
            if (revising && (input.Reason ?? "").Trim().Length == 0) throw new ArgumentException("直した理由を入れてください（前の版との違いが後で分かるように）。");
            input.Body = input.Body ?? "";
            input.Source = input.Source ?? "";
            input.SourceReceiptId = input.SourceReceiptId ?? "";
        }
    }
}
