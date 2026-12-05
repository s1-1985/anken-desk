using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace AnkenDesk.Core
{
    public sealed partial class AnkenDb
    {
        public SalesProject AddSalesProject(string name, string kind, string purpose, DateTimeOffset now)
        {
            var checkedName = ProjectText(name, 200, true);
            var checkedKind = ProjectText(kind, 100, false);
            var checkedPurpose = ProjectText(purpose, 8000, false);
            var id = Guid.NewGuid();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "INSERT INTO sales_project (id, name, kind, purpose, created_at, updated_at) VALUES ($id,$n,$k,$p,$at,$at)";
                cmd.Parameters.AddWithValue("$id", id.ToString("N"));
                cmd.Parameters.AddWithValue("$n", checkedName);
                cmd.Parameters.AddWithValue("$k", checkedKind);
                cmd.Parameters.AddWithValue("$p", checkedPurpose);
                cmd.Parameters.AddWithValue("$at", now.ToString("O", CultureInfo.InvariantCulture));
                cmd.ExecuteNonQuery();
            }
            return GetSalesProject(id)!;
        }

        public IReadOnlyList<SalesProject> ListSalesProjects()
        {
            var result = new List<SalesProject>();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = ProjectSelect + " ORDER BY p.is_closed, julianday(p.updated_at) DESC, p.id";
                using (var reader = cmd.ExecuteReader())
                    while (reader.Read()) result.Add(ReadProject(reader));
            }
            return result;
        }

        public SalesProject? GetSalesProject(Guid id)
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = ProjectSelect + " WHERE p.id=$id";
                cmd.Parameters.AddWithValue("$id", id.ToString("N"));
                using (var reader = cmd.ExecuteReader()) return reader.Read() ? ReadProject(reader) : null;
            }
        }

        /// <summary>完了/再開は親だけの状態。子の単価・回答・結果・フォルダは変更しない。競合時は上書きしない。</summary>
        public void UpdateSalesProject(Guid id, long expectedRevision, string name, string kind, string purpose, bool isClosed, DateTimeOffset now)
        {
            var checkedName = ProjectText(name, 200, true);
            var checkedKind = ProjectText(kind, 100, false);
            var checkedPurpose = ProjectText(purpose, 8000, false);
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE sales_project SET name=$n,kind=$k,purpose=$p,is_closed=$closed,updated_at=$at,revision=revision+1 WHERE id=$id AND revision=$rev";
                cmd.Parameters.AddWithValue("$id", id.ToString("N"));
                cmd.Parameters.AddWithValue("$rev", expectedRevision);
                cmd.Parameters.AddWithValue("$n", checkedName);
                cmd.Parameters.AddWithValue("$k", checkedKind);
                cmd.Parameters.AddWithValue("$p", checkedPurpose);
                cmd.Parameters.AddWithValue("$closed", isClosed ? 1 : 0);
                cmd.Parameters.AddWithValue("$at", now.ToString("O", CultureInfo.InvariantCulture));
                if (cmd.ExecuteNonQuery() != 1)
                    throw new InvalidOperationException("営業案件が他の画面で更新されたか、見つかりません。読み直してから変更してください。");
            }
        }

        /// <summary>既存の見積を親に関連付ける。同じ関連の再実行は何もしない。他の親からの付替えは拒否する。</summary>
        public void LinkQuoteToProject(Guid projectId, long ankenId, DateTimeOffset now)
        {
            using (var conn = Open())
            using (var tx = conn.BeginTransaction(deferred: false))
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.Parameters.AddWithValue("$p", projectId.ToString("N"));
                cmd.Parameters.AddWithValue("$a", ankenId);
                cmd.CommandText = "SELECT COUNT(*) FROM sales_project WHERE id=$p";
                if (Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) != 1)
                    throw new InvalidOperationException("関連付ける営業案件が見つかりません。");
                cmd.CommandText = "SELECT COUNT(*) FROM anken WHERE id=$a";
                if (Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) != 1)
                    throw new InvalidOperationException("関連付ける品番別見積が見つかりません。");
                cmd.CommandText = "SELECT project_id FROM sales_project_anken WHERE anken_id=$a";
                var existing = cmd.ExecuteScalar() as string;
                if (existing != null)
                {
                    if (existing != projectId.ToString("N"))
                        throw new InvalidOperationException("この見積は別の営業案件に関連付けられています。関連を確認し、明示的に解除してから付け直してください。");
                    tx.Commit();
                    return;
                }
                cmd.CommandText = "INSERT INTO sales_project_anken (anken_id,project_id,linked_at) VALUES ($a,$p,$at)";
                cmd.Parameters.AddWithValue("$at", now.ToString("O", CultureInfo.InvariantCulture));
                cmd.ExecuteNonQuery();
                tx.Commit();
            }
        }

        /// <summary>指定した親との関連だけ解除。見積やファイルは削除しない。UIは実行前に本人確認する。</summary>
        public bool UnlinkQuoteFromProject(Guid projectId, long ankenId)
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "DELETE FROM sales_project_anken WHERE project_id=$p AND anken_id=$a";
                cmd.Parameters.AddWithValue("$p", projectId.ToString("N"));
                cmd.Parameters.AddWithValue("$a", ankenId);
                return cmd.ExecuteNonQuery() == 1;
            }
        }

        public IReadOnlyDictionary<long, Guid> ListQuoteProjectLinks()
        {
            var result = new Dictionary<long, Guid>();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT anken_id,project_id FROM sales_project_anken";
                using (var reader = cmd.ExecuteReader())
                    while (reader.Read()) result.Add(reader.GetInt64(0), Guid.Parse(reader.GetString(1)));
            }
            return result;
        }

        public IReadOnlyList<AnkenRecord> ListProjectQuotes(Guid projectId)
        {
            var ids = new HashSet<long>(ListQuoteProjectLinks().Where(kv => kv.Value == projectId).Select(kv => kv.Key));
            return ListAnkens().Where(a => ids.Contains(a.Id)).ToList();
        }

        private const string ProjectSelect = "SELECT p.id,p.name,p.kind,p.purpose,p.is_closed,p.revision,p.created_at,p.updated_at,"
            + "(SELECT COUNT(*) FROM sales_project_anken l WHERE l.project_id=p.id) FROM sales_project p";

        private static SalesProject ReadProject(SqliteDataReader reader) => new SalesProject
        {
            Id = Guid.Parse(reader.GetString(0)), Name = reader.GetString(1), Kind = reader.GetString(2), Purpose = reader.GetString(3),
            IsClosed = reader.GetInt64(4) != 0, Revision = reader.GetInt64(5),
            CreatedAt = DateTimeOffset.ParseExact(reader.GetString(6), "O", CultureInfo.InvariantCulture),
            UpdatedAt = DateTimeOffset.ParseExact(reader.GetString(7), "O", CultureInfo.InvariantCulture), QuoteCount = reader.GetInt32(8),
        };

        private static string ProjectText(string value, int maxLength, bool required)
        {
            var text = (value ?? "").Trim();
            if ((required && text.Length == 0) || text.Length > maxLength)
                throw new ArgumentException(required ? "案件名を1〜" + maxLength + "文字で入力してください。" : "入力は" + maxLength + "文字以内にしてください。");
            return text;
        }
    }
}
