using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace AnkenDesk.Core
{
    /// <summary>得意先（会社）・案件の種類・見積の無い品番（schema 12、PROJECT_HIERARCHY.md）。</summary>
    public sealed partial class AnkenDb
    {
        /// <summary>案件の種類の初期値。種類は登録制で、追加・名前変更・並べ替えができる。</summary>
        public static readonly IReadOnlyList<string> DefaultProjectKinds = new[] { "見積依頼", "増産", "価格", "納期", "品質・技術", "金型", "その他" };

        /// <summary>
        /// 「得意先・種別」の名前から、属する得意先（会社）の名前の候補を作る。
        /// 名前は「得意先名＋全角空白＋種別」で付ける決まり（得意先・種別の画面の説明）なので、最初の全角空白より前を会社名とする。
        /// 全角空白が無い・前が空のときは名前全体。自動の割り当てなので、画面で確認・付け替えできるようにする。
        /// </summary>
        public static string CustomerNameFor(string clientName)
        {
            var name = (clientName ?? "").Trim();
            var space = name.IndexOf('　');
            var head = space > 0 ? name.Substring(0, space).Trim() : "";
            return head.Length > 0 ? head : name;
        }

        // ---- 得意先（会社） ----

        public IReadOnlyList<Customer> ListCustomers()
        {
            var result = new List<Customer>();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT u.id,u.name,(SELECT COUNT(*) FROM client c WHERE c.customer_id=u.id),"
                    + "(SELECT COUNT(*) FROM sales_project p WHERE p.customer_id=u.id) FROM customer u ORDER BY u.name, u.id";
                using (var reader = cmd.ExecuteReader())
                    while (reader.Read())
                        result.Add(new Customer { Id = reader.GetInt64(0), Name = reader.GetString(1), ClientCount = reader.GetInt32(2), ProjectCount = reader.GetInt32(3) });
            }
            return result;
        }

        public Customer AddCustomer(string name)
        {
            var checkedName = CheckCustomerName(name);
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "INSERT INTO customer (name) VALUES ($n); SELECT last_insert_rowid()";
                cmd.Parameters.AddWithValue("$n", checkedName);
                try
                {
                    return new Customer { Id = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture), Name = checkedName };
                }
                catch (SqliteException ex) when (IsUniqueViolation(ex))
                {
                    throw new InvalidOperationException("同じ名前の得意先が既にあります。");
                }
            }
        }

        /// <summary>得意先（会社）の名前を変える。得意先・種別の名前・フォルダは変えない。</summary>
        public void RenameCustomer(long id, string newName)
        {
            var checkedName = CheckCustomerName(newName);
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE customer SET name=$n WHERE id=$id";
                cmd.Parameters.AddWithValue("$n", checkedName);
                cmd.Parameters.AddWithValue("$id", id);
                try
                {
                    if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("得意先が見つかりません。");
                }
                catch (SqliteException ex) when (IsUniqueViolation(ex))
                {
                    throw new InvalidOperationException("同じ名前の得意先が既にあります。");
                }
            }
        }

        /// <summary>
        /// 得意先・種別を、別の得意先（会社）へ付け替える。
        /// その得意先・種別の見積が、得意先の決まった案件に関連付けられていて、案件の得意先と食い違う場合は拒否する。
        /// </summary>
        public void AssignClientToCustomer(long clientId, long customerId)
        {
            using (var conn = Open())
            using (var tx = conn.BeginTransaction(deferred: false))
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.Parameters.AddWithValue("$c", clientId);
                cmd.Parameters.AddWithValue("$u", customerId);
                cmd.CommandText = "SELECT COUNT(*) FROM client WHERE id=$c";
                if (Count(cmd) != 1) throw new InvalidOperationException("得意先・種別が見つかりません。");
                cmd.CommandText = "SELECT COUNT(*) FROM customer WHERE id=$u";
                if (Count(cmd) != 1) throw new InvalidOperationException("得意先が見つかりません。");
                cmd.CommandText = "SELECT COUNT(*) FROM anken a JOIN sales_project_anken l ON l.anken_id=a.id JOIN sales_project p ON p.id=l.project_id "
                    + "WHERE a.client_id=$c AND p.customer_id IS NOT NULL AND p.customer_id<>$u";
                if (Count(cmd) > 0)
                    throw new InvalidOperationException("この得意先・種別の見積が、別の得意先の案件に関連付けられています。先に案件の得意先か関連付けを見直してください。");
                cmd.CommandText = "UPDATE client SET customer_id=$u WHERE id=$c";
                cmd.ExecuteNonQuery();
                tx.Commit();
            }
        }

        /// <summary>得意先・種別も案件も無い得意先だけ削除できる。</summary>
        public void DeleteCustomer(long id)
        {
            using (var conn = Open())
            using (var tx = conn.BeginTransaction(deferred: false))
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.Parameters.AddWithValue("$u", id);
                cmd.CommandText = "SELECT (SELECT COUNT(*) FROM client WHERE customer_id=$u)+(SELECT COUNT(*) FROM sales_project WHERE customer_id=$u)";
                if (Count(cmd) > 0) throw new InvalidOperationException("得意先・種別か案件があるため、削除できません。");
                cmd.CommandText = "DELETE FROM customer WHERE id=$u";
                if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("得意先が見つかりません。");
                tx.Commit();
            }
        }

        /// <summary>
        /// 得意先（会社）をまとめる。fromに属する得意先・種別と案件（子の案件を含む）を、すべてintoへ移し、fromを削除する。
        /// 自動作成で同じ会社が2つに分かれたときに使う。得意先・種別の名前・フォルダと、見積の関連付けは変えない。
        /// </summary>
        public void MergeCustomer(long fromId, long intoId, DateTimeOffset now)
        {
            if (fromId == intoId) throw new InvalidOperationException("同じ得意先どうしはまとめられません。");
            using (var conn = Open())
            using (var tx = conn.BeginTransaction(deferred: false))
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.Parameters.AddWithValue("$from", fromId);
                cmd.Parameters.AddWithValue("$into", intoId);
                cmd.Parameters.AddWithValue("$at", now.ToString("O", CultureInfo.InvariantCulture));
                cmd.CommandText = "SELECT COUNT(*) FROM customer WHERE id IN ($from,$into)";
                if (Count(cmd) != 2) throw new InvalidOperationException("得意先が見つかりません。");
                cmd.CommandText = "UPDATE client SET customer_id=$into WHERE customer_id=$from";
                cmd.ExecuteNonQuery();
                // 得意先は親子でそろっているので、fromの案件をまとめて移しても親子の食い違いは生じない。
                cmd.CommandText = "UPDATE sales_project SET customer_id=$into,updated_at=$at,revision=revision+1 WHERE customer_id=$from";
                cmd.ExecuteNonQuery();
                cmd.CommandText = "DELETE FROM customer WHERE id=$from";
                cmd.ExecuteNonQuery();
                tx.Commit();
            }
        }

        // ---- 案件の種類 ----

        public IReadOnlyList<string> ListProjectKinds()
        {
            var result = new List<string>();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT name FROM project_kind ORDER BY sort, name";
                using (var reader = cmd.ExecuteReader())
                    while (reader.Read()) result.Add(reader.GetString(0));
            }
            return result;
        }

        public void AddProjectKind(string name)
        {
            var checkedName = CheckKindName(name);
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "INSERT INTO project_kind (name, sort) VALUES ($n, (SELECT COALESCE(MAX(sort),0)+1 FROM project_kind))";
                cmd.Parameters.AddWithValue("$n", checkedName);
                try
                {
                    cmd.ExecuteNonQuery();
                }
                catch (SqliteException ex) when (IsUniqueViolation(ex))
                {
                    throw new InvalidOperationException("同じ名前の種類が既にあります。");
                }
            }
        }

        /// <summary>種類の名前を変える。その種類の案件も、新しい名前にそろえる。</summary>
        public void RenameProjectKind(string oldName, string newName)
        {
            var checkedName = CheckKindName(newName);
            using (var conn = Open())
            using (var tx = conn.BeginTransaction(deferred: false))
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.Parameters.AddWithValue("$o", oldName ?? "");
                cmd.Parameters.AddWithValue("$n", checkedName);
                cmd.CommandText = "SELECT COUNT(*) FROM project_kind WHERE name=$n AND name<>$o";
                if (Count(cmd) > 0) throw new InvalidOperationException("同じ名前の種類が既にあります。");
                cmd.CommandText = "UPDATE project_kind SET name=$n WHERE name=$o";
                if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("種類が見つかりません。");
                cmd.CommandText = "UPDATE sales_project SET kind=$n WHERE kind=$o";
                cmd.ExecuteNonQuery();
                tx.Commit();
            }
        }

        /// <summary>案件で使われていない種類だけ削除できる。</summary>
        public void DeleteProjectKind(string name)
        {
            using (var conn = Open())
            using (var tx = conn.BeginTransaction(deferred: false))
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.Parameters.AddWithValue("$n", name ?? "");
                cmd.CommandText = "SELECT COUNT(*) FROM sales_project WHERE kind=$n";
                if (Count(cmd) > 0) throw new InvalidOperationException("この種類の案件があるため、削除できません。");
                cmd.CommandText = "DELETE FROM project_kind WHERE name=$n";
                if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("種類が見つかりません。");
                tx.Commit();
            }
        }

        /// <summary>種類の並びを変える。今の一覧と同じ名前を、過不足なく渡す。</summary>
        public void SetProjectKindOrder(IReadOnlyList<string> names)
        {
            if (names == null) throw new ArgumentNullException(nameof(names));
            using (var conn = Open())
            using (var tx = conn.BeginTransaction(deferred: false))
            {
                var current = new List<string>();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "SELECT name FROM project_kind";
                    using (var reader = cmd.ExecuteReader()) while (reader.Read()) current.Add(reader.GetString(0));
                }
                if (names.Count != current.Count || names.Distinct(StringComparer.Ordinal).Count() != names.Count
                    || names.Any(n => !current.Contains(n, StringComparer.Ordinal)))
                    throw new InvalidOperationException("種類の一覧が他の画面で変わりました。読み直してから並べ替えてください。");
                for (var i = 0; i < names.Count; i++)
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = "UPDATE project_kind SET sort=$s WHERE name=$n";
                        cmd.Parameters.AddWithValue("$s", i + 1);
                        cmd.Parameters.AddWithValue("$n", names[i]);
                        cmd.ExecuteNonQuery();
                    }
                tx.Commit();
            }
        }

        // ---- 見積の無い品番 ----

        public ProjectPart AddProjectPart(Guid projectId, string partNumber, string partName, DateTimeOffset now)
        {
            var number = ProjectText(partNumber, 100, true, "品番");
            var name = ProjectText(partName, 200, false, "品名");
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.Parameters.AddWithValue("$p", projectId.ToString("N"));
                cmd.CommandText = "SELECT COUNT(*) FROM sales_project WHERE id=$p";
                if (Count(cmd) != 1) throw new InvalidOperationException("品番を置く案件が見つかりません。");
                return InsertProjectPart(cmd, projectId, number, name, now);
            }
        }

        private static ProjectPart InsertProjectPart(SqliteCommand cmd, Guid projectId, string number, string name, DateTimeOffset now)
        {
            var id = Guid.NewGuid();
            cmd.Parameters.Clear();
            cmd.CommandText = "INSERT INTO project_part (id,project_id,part_number,part_name,created_at) VALUES ($id,$p,$num,$name,$at)";
            cmd.Parameters.AddWithValue("$id", id.ToString("N"));
            cmd.Parameters.AddWithValue("$p", projectId.ToString("N"));
            cmd.Parameters.AddWithValue("$num", number);
            cmd.Parameters.AddWithValue("$name", name);
            cmd.Parameters.AddWithValue("$at", now.ToString("O", CultureInfo.InvariantCulture));
            cmd.ExecuteNonQuery();
            return new ProjectPart { Id = id, ProjectId = projectId, PartNumber = number, PartName = name, CreatedAt = now };
        }

        public IReadOnlyList<ProjectPart> ListProjectParts(Guid projectId)
        {
            var result = new List<ProjectPart>();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT id,project_id,part_number,part_name,created_at FROM project_part WHERE project_id=$p ORDER BY part_number, created_at, id";
                cmd.Parameters.AddWithValue("$p", projectId.ToString("N"));
                using (var reader = cmd.ExecuteReader())
                    while (reader.Read())
                        result.Add(new ProjectPart
                        {
                            Id = Guid.Parse(reader.GetString(0)), ProjectId = Guid.Parse(reader.GetString(1)),
                            PartNumber = reader.GetString(2), PartName = reader.GetString(3),
                            CreatedAt = DateTimeOffset.ParseExact(reader.GetString(4), "O", CultureInfo.InvariantCulture),
                        });
            }
            return result;
        }

        /// <summary>案件から品番（見積の無いもの）を外す。UIは実行前に本人確認する。</summary>
        public bool RemoveProjectPart(Guid partId)
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "DELETE FROM project_part WHERE id=$id";
                cmd.Parameters.AddWithValue("$id", partId.ToString("N"));
                return cmd.ExecuteNonQuery() == 1;
            }
        }

        // ---- 内部 ----

        /// <summary>得意先・種別の追加時に、属する得意先（会社）を決める（無ければ作る）。</summary>
        private static long EnsureCustomerFor(SqliteConnection conn, SqliteTransaction tx, string clientName)
        {
            var name = CustomerNameFor(clientName);
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.Parameters.AddWithValue("$n", name);
                cmd.CommandText = "INSERT OR IGNORE INTO customer (name) VALUES ($n)";
                cmd.ExecuteNonQuery();
                cmd.CommandText = "SELECT id FROM customer WHERE name=$n";
                return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
        }

        /// <summary>schema 12への移行：得意先（会社）の作成と割り当て、案件の得意先、種類の一覧。既存の行は消さない。</summary>
        private static void MigrateCustomersAndKinds(SqliteConnection conn, SqliteTransaction tx)
        {
            var clients = new List<(long Id, string Name)>();
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "SELECT id,name FROM client ORDER BY id";
                using (var reader = cmd.ExecuteReader()) while (reader.Read()) clients.Add((reader.GetInt64(0), reader.GetString(1)));
            }
            foreach (var client in clients)
            {
                var customer = EnsureCustomerFor(conn, tx, client.Name);
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "UPDATE client SET customer_id=$u WHERE id=$c";
                    cmd.Parameters.AddWithValue("$u", customer);
                    cmd.Parameters.AddWithValue("$c", client.Id);
                    cmd.ExecuteNonQuery();
                }
            }

            // 案件の得意先：関連付け済みの見積の会社が1社だけなら、その会社。0社・2社以上は空のまま（画面で選ぶ）。
            Exec(conn, tx, "UPDATE sales_project SET customer_id=("
                + "SELECT MIN(c.customer_id) FROM sales_project_anken l JOIN anken a ON a.id=l.anken_id JOIN client c ON c.id=a.client_id WHERE l.project_id=sales_project.id) "
                + "WHERE (SELECT COUNT(DISTINCT c.customer_id) FROM sales_project_anken l JOIN anken a ON a.id=l.anken_id JOIN client c ON c.id=a.client_id WHERE l.project_id=sales_project.id)=1");

            // 種類：旧「見積」は「見積依頼」と読み替える。初期の一覧のあとに、既存の案件で使われている種類を足す。
            Exec(conn, tx, "UPDATE sales_project SET kind='見積依頼' WHERE kind='見積'");
            var kinds = new List<string>(DefaultProjectKinds);
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "SELECT DISTINCT kind FROM sales_project WHERE kind<>'' ORDER BY kind";
                using (var reader = cmd.ExecuteReader())
                    while (reader.Read())
                        if (!kinds.Contains(reader.GetString(0), StringComparer.Ordinal)) kinds.Add(reader.GetString(0));
            }
            for (var i = 0; i < kinds.Count; i++)
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "INSERT INTO project_kind (name, sort) VALUES ($n,$s)";
                    cmd.Parameters.AddWithValue("$n", kinds[i]);
                    cmd.Parameters.AddWithValue("$s", i + 1);
                    cmd.ExecuteNonQuery();
                }
        }

        private static long Count(SqliteCommand cmd) => Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);

        private static string CheckCustomerName(string name)
        {
            var text = (name ?? "").Trim();
            if (text.Length == 0 || text.Length > 200) throw new ArgumentException("得意先の名前を1〜200文字で入力してください。");
            return text;
        }

        private static string CheckKindName(string name)
        {
            var text = (name ?? "").Trim();
            if (text.Length == 0 || text.Length > 100) throw new ArgumentException("種類の名前を1〜100文字で入力してください。");
            return text;
        }
    }
}
