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
            => AddSalesProject(name, kind, purpose, null, null, null, now);

        /// <summary>
        /// 案件を登録する。親を指定すると、その案件の中の子の案件になり、得意先は親と同じになる（違う得意先は拒否）。
        /// </summary>
        public SalesProject AddSalesProject(string name, string kind, string purpose, long? customerId, Guid? parentId, DateTime? dueDate, DateTimeOffset now)
            => AddSalesProject(name, kind, purpose, "", "", customerId, parentId, dueDate, now);

        /// <summary>
        /// 案件を、戦略・制約も含めて登録する。空でない目的・戦略・制約は、形成の履歴の最初の1件として残す（理由は空）。
        /// </summary>
        public SalesProject AddSalesProject(string name, string kind, string purpose, string strategy, string constraints,
            long? customerId, Guid? parentId, DateTime? dueDate, DateTimeOffset now)
        {
            var checkedName = ProjectText(name, 200, true);
            var checkedKind = ProjectText(kind, 100, false);
            var checkedPurpose = ProjectText(purpose, 8000, false);
            var checkedStrategy = ProjectText(strategy, 8000, false);
            var checkedConstraints = ProjectText(constraints, 8000, false);
            var id = Guid.NewGuid();
            using (var conn = Open())
            using (var tx = conn.BeginTransaction(deferred: false))
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                var customer = customerId;
                if (parentId.HasValue)
                {
                    if (!TryProjectCustomer(cmd, parentId.Value, out var parentCustomer)) throw new InvalidOperationException("親の案件が見つかりません。");
                    if (customerId.HasValue && parentCustomer != customerId)
                        throw new InvalidOperationException("子の案件の得意先は、親の案件と同じにしてください。");
                    customer = parentCustomer;
                }
                if (customer.HasValue) RequireCustomer(cmd, customer.Value);
                cmd.CommandText = "INSERT INTO sales_project (id, name, kind, purpose, strategy, constraint_text, parent_id, customer_id, due_date, created_at, updated_at) "
                    + "VALUES ($id,$n,$k,$p,$pst,$pco,$parent,$customer,$due,$at,$at)";
                cmd.Parameters.AddWithValue("$id", id.ToString("N"));
                cmd.Parameters.AddWithValue("$n", checkedName);
                cmd.Parameters.AddWithValue("$k", checkedKind);
                cmd.Parameters.AddWithValue("$p", checkedPurpose);
                cmd.Parameters.AddWithValue("$pst", checkedStrategy);
                cmd.Parameters.AddWithValue("$pco", checkedConstraints);
                cmd.Parameters.AddWithValue("$parent", (object?)parentId?.ToString("N") ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$customer", (object?)customer ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$due", (object?)dueDate?.ToString(DateFormat, CultureInfo.InvariantCulture) ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$at", now.ToString("O", CultureInfo.InvariantCulture));
                cmd.ExecuteNonQuery();
                RecordPolicyChanges(cmd, id, ProjectPolicyTexts.Empty, new ProjectPolicyTexts(checkedPurpose, checkedStrategy, checkedConstraints), "", now);
                tx.Commit();
            }
            return GetSalesProject(id)!;
        }

        /// <summary>
        /// 案件の得意先を変える。子の案件にも同じ得意先を付ける。子の案件だけを変えることはできない（親に合わせる）。
        /// 関連付け済みの見積の得意先と食い違う場合は拒否する。nullは未設定に戻す。
        /// </summary>
        public void SetSalesProjectCustomer(Guid id, long expectedRevision, long? customerId, DateTimeOffset now)
        {
            using (var conn = Open())
            using (var tx = conn.BeginTransaction(deferred: false))
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.Parameters.AddWithValue("$id", id.ToString("N"));
                cmd.CommandText = "SELECT parent_id FROM sales_project WHERE id=$id";
                var parent = cmd.ExecuteScalar();
                if (parent == null) throw new InvalidOperationException("案件が見つかりません。");
                if (!(parent is DBNull)) throw new InvalidOperationException("子の案件の得意先は、親の案件に合わせます。親の案件で変えてください。");
                if (customerId.HasValue) RequireCustomer(cmd, customerId.Value);
                var tree = Subtree(cmd, id);
                if (customerId.HasValue) CheckQuotesMatchCustomer(cmd, tree, customerId.Value);
                cmd.CommandText = "UPDATE sales_project SET customer_id=$u,updated_at=$at,revision=revision+1 WHERE id=$id AND revision=$rev";
                cmd.Parameters.AddWithValue("$u", (object?)customerId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$rev", expectedRevision);
                cmd.Parameters.AddWithValue("$at", now.ToString("O", CultureInfo.InvariantCulture));
                if (cmd.ExecuteNonQuery() != 1)
                    throw new InvalidOperationException("案件が他の画面で更新されたか、見つかりません。読み直してから変更してください。");
                SetSubtreeCustomer(cmd, tree.Where(t => t != id), customerId);
                tx.Commit();
            }
        }

        /// <summary>案件の期限を変える（nullは期限なし）。</summary>
        public void SetSalesProjectDueDate(Guid id, long expectedRevision, DateTime? dueDate, DateTimeOffset now)
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE sales_project SET due_date=$due,updated_at=$at,revision=revision+1 WHERE id=$id AND revision=$rev";
                cmd.Parameters.AddWithValue("$id", id.ToString("N"));
                cmd.Parameters.AddWithValue("$rev", expectedRevision);
                cmd.Parameters.AddWithValue("$due", (object?)dueDate?.ToString(DateFormat, CultureInfo.InvariantCulture) ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$at", now.ToString("O", CultureInfo.InvariantCulture));
                if (cmd.ExecuteNonQuery() != 1)
                    throw new InvalidOperationException("案件が他の画面で更新されたか、見つかりません。読み直してから変更してください。");
            }
        }

        /// <summary>
        /// 案件を別の案件の中へ移す（nullは得意先の直下へ）。自分や自分の子の中へは移せない。
        /// 親の下へ移すときは、得意先を親に合わせる（関連付け済みの見積と食い違う場合は拒否）。
        /// </summary>
        public void MoveSalesProject(Guid id, long expectedRevision, Guid? newParentId, DateTimeOffset now)
        {
            using (var conn = Open())
            using (var tx = conn.BeginTransaction(deferred: false))
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.Parameters.AddWithValue("$id", id.ToString("N"));
                if (!TryProjectCustomer(cmd, id, out var movedCustomer)) throw new InvalidOperationException("案件が見つかりません。");
                var tree = Subtree(cmd, id);
                long? customer = movedCustomer;
                if (newParentId.HasValue)
                {
                    if (tree.Contains(newParentId.Value)) throw new InvalidOperationException("案件を、自分自身や自分の中の案件の下へは移せません。");
                    if (!TryProjectCustomer(cmd, newParentId.Value, out var parentCustomer)) throw new InvalidOperationException("移し先の案件が見つかりません。");
                    if (parentCustomer != movedCustomer)
                    {
                        if (!parentCustomer.HasValue)
                            throw new InvalidOperationException("移し先の案件に得意先がありません。先に移し先の案件の得意先を設定してください。");
                        CheckQuotesMatchCustomer(cmd, tree, parentCustomer.Value);
                    }
                    customer = parentCustomer;
                }
                cmd.CommandText = "UPDATE sales_project SET parent_id=$parent,updated_at=$at,revision=revision+1 WHERE id=$id AND revision=$rev";
                cmd.Parameters.AddWithValue("$parent", (object?)newParentId?.ToString("N") ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$rev", expectedRevision);
                cmd.Parameters.AddWithValue("$at", now.ToString("O", CultureInfo.InvariantCulture));
                if (cmd.ExecuteNonQuery() != 1)
                    throw new InvalidOperationException("案件が他の画面で更新されたか、見つかりません。読み直してから変更してください。");
                if (newParentId.HasValue) SetSubtreeCustomer(cmd, tree, customer);
                tx.Commit();
            }
        }

        /// <summary>案件と、その中の子・孫の案件のID（自分を含む）。</summary>
        public IReadOnlyList<Guid> ListSalesProjectSubtree(Guid id)
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
                return Subtree(cmd, id);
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
            using (var tx = conn.BeginTransaction(deferred: false))
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                var wasClosed = ReadClosed(cmd, id);
                var before = ReadPolicyTexts(cmd, id);
                cmd.Parameters.Clear();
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
                // 完了・再開を切り替えたら、結果の記録なしとして履歴に残す
                if (wasClosed.HasValue && wasClosed.Value != isClosed) InsertProjectEvent(cmd, id, isClosed, "", "", "", now);
                if (before != null) RecordPolicyChanges(cmd, id, before, before.WithPurpose(checkedPurpose), "", now);
                tx.Commit();
            }
        }

        /// <summary>
        /// 案件の内容を、得意先と期限も含めて1回で保存する（途中で拒否されたら何も変えない）。
        /// 得意先を変えられるのは一番上の案件だけで、子・孫にも同じ得意先が付く。子の案件は親の得意先のままにする。
        /// 関連付け済みの見積の得意先と食い違う得意先は拒否する。競合時は上書きしない。
        /// </summary>
        public void UpdateSalesProject(Guid id, long expectedRevision, string name, string kind, string purpose, bool isClosed,
            long? customerId, DateTime? dueDate, DateTimeOffset now)
            => UpdateSalesProject(id, expectedRevision, name, kind, purpose, null, null, "", isClosed, customerId, dueDate, now);

        /// <summary>
        /// 案件の内容を、戦略・制約と得意先・期限も含めて1回で保存する。strategy・constraintsがnullなら今の値のまま。
        /// 目的・戦略・制約のうち変わったものは、policyReasonを理由として変更の履歴に1件ずつ残す（DECISIONS.md 21）。
        /// </summary>
        public void UpdateSalesProject(Guid id, long expectedRevision, string name, string kind, string purpose,
            string? strategy, string? constraints, string policyReason, bool isClosed,
            long? customerId, DateTime? dueDate, DateTimeOffset now)
        {
            var checkedName = ProjectText(name, 200, true);
            var checkedKind = ProjectText(kind, 100, false);
            var checkedPurpose = ProjectText(purpose, 8000, false);
            var checkedStrategy = strategy == null ? null : ProjectText(strategy, 8000, false);
            var checkedConstraints = constraints == null ? null : ProjectText(constraints, 8000, false);
            var checkedReason = ProjectText(policyReason, 8000, false);
            using (var conn = Open())
            using (var tx = conn.BeginTransaction(deferred: false))
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "SELECT parent_id, customer_id, is_closed, purpose, strategy, constraint_text FROM sales_project WHERE id=$id";
                cmd.Parameters.AddWithValue("$id", id.ToString("N"));
                bool isChild;
                long? current;
                bool wasClosed;
                ProjectPolicyTexts before;
                using (var reader = cmd.ExecuteReader())
                {
                    if (!reader.Read()) throw new InvalidOperationException("営業案件が他の画面で更新されたか、見つかりません。読み直してから変更してください。");
                    isChild = !reader.IsDBNull(0);
                    current = reader.IsDBNull(1) ? (long?)null : reader.GetInt64(1);
                    wasClosed = reader.GetInt64(2) == 1;
                    before = new ProjectPolicyTexts(reader.GetString(3), reader.GetString(4), reader.GetString(5));
                }
                var after = new ProjectPolicyTexts(checkedPurpose, checkedStrategy ?? before.Strategy, checkedConstraints ?? before.Constraints);

                var changed = current != customerId;
                if (changed && isChild) throw new InvalidOperationException("子の案件の得意先は、親の案件に合わせます。親の案件で変えてください。");
                var tree = changed ? Subtree(cmd, id) : new List<Guid>();
                if (changed && customerId.HasValue)
                {
                    RequireCustomer(cmd, customerId.Value);
                    CheckQuotesMatchCustomer(cmd, tree, customerId.Value);
                }

                cmd.CommandText = "UPDATE sales_project SET name=$n,kind=$k,purpose=$p,strategy=$pst,constraint_text=$pco,is_closed=$closed,customer_id=$u,due_date=$due,"
                    + "updated_at=$at,revision=revision+1 WHERE id=$id AND revision=$rev";
                cmd.Parameters.AddWithValue("$rev", expectedRevision);
                cmd.Parameters.AddWithValue("$n", checkedName);
                cmd.Parameters.AddWithValue("$k", checkedKind);
                cmd.Parameters.AddWithValue("$p", after.Purpose);
                cmd.Parameters.AddWithValue("$pst", after.Strategy);
                cmd.Parameters.AddWithValue("$pco", after.Constraints);
                cmd.Parameters.AddWithValue("$closed", isClosed ? 1 : 0);
                cmd.Parameters.AddWithValue("$u", (object?)customerId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$due", (object?)dueDate?.ToString(DateFormat, CultureInfo.InvariantCulture) ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$at", now.ToString("O", CultureInfo.InvariantCulture));
                if (cmd.ExecuteNonQuery() != 1)
                    throw new InvalidOperationException("営業案件が他の画面で更新されたか、見つかりません。読み直してから変更してください。");
                if (changed) SetSubtreeCustomer(cmd, tree.Where(t => t != id), customerId);
                if (wasClosed != isClosed) InsertProjectEvent(cmd, id, isClosed, "", "", "", now);
                RecordPolicyChanges(cmd, id, before, after, checkedReason, now);
                tx.Commit();
            }
        }

        /// <summary>案件の中の、直下の子の案件。</summary>
        public IReadOnlyList<SalesProject> ListChildProjects(Guid parentId)
            => ListSalesProjects().Where(p => p.ParentId == parentId).ToList();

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
                // 1案件＝1得意先：案件の得意先が決まっていれば、違う得意先の見積は関連付けない。
                cmd.CommandText = "SELECT COUNT(*) FROM sales_project p, anken a JOIN client c ON c.id=a.client_id "
                    + "WHERE p.id=$p AND a.id=$a AND p.customer_id IS NOT NULL AND c.customer_id IS NOT NULL AND p.customer_id<>c.customer_id";
                if (Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) > 0)
                    throw new InvalidOperationException("この見積の得意先は、案件の得意先と違います。得意先の同じ案件に関連付けてください。");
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
            + "(SELECT COUNT(*) FROM sales_project_anken l WHERE l.project_id=p.id),"
            + "p.parent_id,p.customer_id,COALESCE(u.name,''),p.due_date,"
            + "(SELECT COUNT(*) FROM sales_project ch WHERE ch.parent_id=p.id),"
            + "(SELECT COUNT(*) FROM project_part pp WHERE pp.project_id=p.id),"
            + "p.strategy,p.constraint_text,p.folder_path "
            + "FROM sales_project p LEFT JOIN customer u ON u.id=p.customer_id";

        // ProjectSelectの全列（0〜17）を読む。
        private static SalesProject ReadProject(SqliteDataReader reader)
        {
            var project = ReadProjectBase(reader);
            project.ParentId = reader.IsDBNull(9) ? (Guid?)null : Guid.Parse(reader.GetString(9));
            project.CustomerId = reader.IsDBNull(10) ? (long?)null : reader.GetInt64(10);
            project.CustomerName = reader.GetString(11);
            project.DueDate = reader.IsDBNull(12) ? (DateTime?)null : DateTime.ParseExact(reader.GetString(12), DateFormat, CultureInfo.InvariantCulture);
            project.ChildCount = reader.GetInt32(13);
            project.PartCount = reader.GetInt32(14);
            project.Strategy = reader.GetString(15);
            project.Constraints = reader.GetString(16);
            project.FolderPath = reader.GetString(17);
            return project;
        }

        // 先頭9列（ID〜関連見積数）だけを読む。進捗の集計など、別の列を後ろに続ける問い合わせで使う。
        private static SalesProject ReadProjectBase(SqliteDataReader reader) => new SalesProject
        {
            Id = Guid.Parse(reader.GetString(0)), Name = reader.GetString(1), Kind = reader.GetString(2), Purpose = reader.GetString(3),
            IsClosed = reader.GetInt64(4) != 0, Revision = reader.GetInt64(5),
            CreatedAt = DateTimeOffset.ParseExact(reader.GetString(6), "O", CultureInfo.InvariantCulture),
            UpdatedAt = DateTimeOffset.ParseExact(reader.GetString(7), "O", CultureInfo.InvariantCulture), QuoteCount = reader.GetInt32(8),
        };

        private static string ProjectText(string value, int maxLength, bool required) => ProjectText(value, maxLength, required, "案件名");

        private static string ProjectText(string value, int maxLength, bool required, string label)
        {
            var text = (value ?? "").Trim();
            if ((required && text.Length == 0) || text.Length > maxLength)
                throw new ArgumentException(required ? label + "を1〜" + maxLength + "文字で入力してください。" : "入力は" + maxLength + "文字以内にしてください。");
            return text;
        }

        // 案件の得意先を読む。案件が無ければ偽。得意先が未設定ならcustomerはnull。
        private static bool TryProjectCustomer(SqliteCommand cmd, Guid projectId, out long? customer)
        {
            cmd.CommandText = "SELECT customer_id FROM sales_project WHERE id=$pc";
            if (cmd.Parameters.Contains("$pc")) cmd.Parameters.Remove(cmd.Parameters["$pc"]);
            cmd.Parameters.AddWithValue("$pc", projectId.ToString("N"));
            customer = null;
            using (var reader = cmd.ExecuteReader())
            {
                if (!reader.Read()) return false;
                customer = reader.IsDBNull(0) ? (long?)null : reader.GetInt64(0);
                return true;
            }
        }

        private static void RequireCustomer(SqliteCommand cmd, long customerId)
        {
            cmd.CommandText = "SELECT COUNT(*) FROM customer WHERE id=$rc";
            if (cmd.Parameters.Contains("$rc")) cmd.Parameters.Remove(cmd.Parameters["$rc"]);
            cmd.Parameters.AddWithValue("$rc", customerId);
            if (Count(cmd) != 1) throw new InvalidOperationException("得意先が見つかりません。");
        }

        private static List<Guid> Subtree(SqliteCommand cmd, Guid id)
        {
            cmd.CommandText = "WITH RECURSIVE t(id) AS (SELECT $st UNION SELECT p.id FROM sales_project p JOIN t ON p.parent_id=t.id) SELECT id FROM t";
            if (cmd.Parameters.Contains("$st")) cmd.Parameters.Remove(cmd.Parameters["$st"]);
            cmd.Parameters.AddWithValue("$st", id.ToString("N"));
            var result = new List<Guid>();
            using (var reader = cmd.ExecuteReader()) while (reader.Read()) result.Add(Guid.Parse(reader.GetString(0)));
            return result;
        }

        // 案件（と子）に関連付け済みの見積の得意先が、指定の得意先と食い違えば拒否する。得意先未設定の得意先・種別は対象外。
        private static void CheckQuotesMatchCustomer(SqliteCommand cmd, IEnumerable<Guid> projects, long customerId)
        {
            foreach (var project in projects)
            {
                cmd.CommandText = "SELECT COUNT(*) FROM sales_project_anken l JOIN anken a ON a.id=l.anken_id JOIN client c ON c.id=a.client_id "
                    + "WHERE l.project_id=$cq AND c.customer_id IS NOT NULL AND c.customer_id<>$cu";
                if (cmd.Parameters.Contains("$cq")) cmd.Parameters.Remove(cmd.Parameters["$cq"]);
                if (cmd.Parameters.Contains("$cu")) cmd.Parameters.Remove(cmd.Parameters["$cu"]);
                cmd.Parameters.AddWithValue("$cq", project.ToString("N"));
                cmd.Parameters.AddWithValue("$cu", customerId);
                if (Count(cmd) > 0)
                    throw new InvalidOperationException("この案件（または中の案件）に、別の得意先の見積が関連付けられています。先に関連付けを見直してください。");
            }
        }

        private static void SetSubtreeCustomer(SqliteCommand cmd, IEnumerable<Guid> projects, long? customerId)
        {
            foreach (var project in projects)
            {
                cmd.CommandText = "UPDATE sales_project SET customer_id=$sc WHERE id=$sp";
                if (cmd.Parameters.Contains("$sc")) cmd.Parameters.Remove(cmd.Parameters["$sc"]);
                if (cmd.Parameters.Contains("$sp")) cmd.Parameters.Remove(cmd.Parameters["$sp"]);
                cmd.Parameters.AddWithValue("$sc", (object?)customerId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$sp", project.ToString("N"));
                cmd.ExecuteNonQuery();
            }
        }
    }
}
