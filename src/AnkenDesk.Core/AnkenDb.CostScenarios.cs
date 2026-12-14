using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace AnkenDesk.Core
{
    // EstiCompareから移植した原価内訳の保存（COST_ESTIMATE.md）。EstiCompareはクラウド（Firestore）に保存していたが、
    // このアプリでは業務DBの cost_scenario 表に保存する。中身はEstiCompareと同じ項目名のJSON。
    public sealed partial class AnkenDb
    {
        private const string CostScenarioColumns = "id,kind,name,notes,part_number,project_id,anken_id,data,revision,created_at,updated_at";

        /// <summary>保存した原価内訳を、更新の新しい順に返す。kind を指定するとその種類だけ。</summary>
        public IReadOnlyList<CostScenario> ListCostScenarios(string? kind = null)
        {
            if (kind != null && !CostScenarioKinds.IsValid(kind)) throw new ArgumentException("保存データの種類が不正です。");
            var result = new List<CostScenario>();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT " + CostScenarioColumns + " FROM cost_scenario"
                    + (kind == null ? "" : " WHERE kind=$k") + " ORDER BY updated_at DESC, name";
                if (kind != null) cmd.Parameters.AddWithValue("$k", kind);
                using (var reader = cmd.ExecuteReader())
                    while (reader.Read()) result.Add(ReadCostScenario(reader));
            }
            return result;
        }

        /// <summary>
        /// 営業案件の原価内訳（案件画面のタブ用）。案件に直接ひも付けたものと、案件の見積（品番）にひも付けたものを、更新の新しい順に返す。
        /// 中の案件（子）の分は含めない（子の案件画面で見る）。
        /// </summary>
        public IReadOnlyList<CostScenario> ListCostScenariosForProject(Guid projectId)
        {
            var quoteIds = new HashSet<long>(ListProjectQuotes(projectId).Select(a => a.Id));
            return ListCostScenarios()
                .Where(s => s.ProjectId == projectId || (s.AnkenId.HasValue && quoteIds.Contains(s.AnkenId.Value)))
                .ToList();
        }

        /// <summary>見積（品番）にひも付けた原価内訳を、更新の新しい順に返す（見積詳細のタブ用）。</summary>
        public IReadOnlyList<CostScenario> ListCostScenariosForAnken(long ankenId) =>
            ListCostScenarios().Where(s => s.AnkenId == ankenId).ToList();

        public CostScenario? GetCostScenario(Guid id)
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT " + CostScenarioColumns + " FROM cost_scenario WHERE id=$id";
                cmd.Parameters.AddWithValue("$id", id.ToString("N"));
                using (var reader = cmd.ExecuteReader())
                    return reader.Read() ? ReadCostScenario(reader) : null;
            }
        }

        /// <summary>新しく保存する。名前が空なら拒否。営業案件・見積を指定するときは、存在するものに限る。</summary>
        public CostScenario AddCostScenario(string kind, string name, string notes, CostScenarioData data, Guid? projectId, long? ankenId, DateTimeOffset now)
        {
            if (!CostScenarioKinds.IsValid(kind)) throw new ArgumentException("保存データの種類が不正です。");
            var checkedName = ProjectText(name, 200, true, "保存名");
            var checkedNotes = ProjectText(notes, 8000, false);
            var json = CostScenarioJson(kind, data);
            var id = Guid.NewGuid();
            using (var conn = Open())
            using (var tx = conn.BeginTransaction(deferred: false))
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                RequireCostLinks(cmd, projectId, ankenId);
                cmd.Parameters.Clear();
                cmd.CommandText = "INSERT INTO cost_scenario (" + CostScenarioColumns + ") VALUES ($id,$k,$n,$notes,$pn,$p,$a,$d,1,$at,$at)";
                cmd.Parameters.AddWithValue("$id", id.ToString("N"));
                cmd.Parameters.AddWithValue("$k", kind);
                cmd.Parameters.AddWithValue("$n", checkedName);
                cmd.Parameters.AddWithValue("$notes", checkedNotes);
                cmd.Parameters.AddWithValue("$pn", data.PartNumberFor(kind));
                cmd.Parameters.AddWithValue("$p", (object?)projectId?.ToString("N") ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$a", (object?)ankenId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$d", json);
                cmd.Parameters.AddWithValue("$at", now.ToString("O", CultureInfo.InvariantCulture));
                cmd.ExecuteNonQuery();
                tx.Commit();
            }
            return GetCostScenario(id)!;
        }

        /// <summary>上書き保存する。種類は変えられない。他の画面で先に更新されていたら拒否する。</summary>
        public CostScenario UpdateCostScenario(Guid id, long expectedRevision, string name, string notes, CostScenarioData data, Guid? projectId, long? ankenId, DateTimeOffset now)
        {
            var checkedName = ProjectText(name, 200, true, "保存名");
            var checkedNotes = ProjectText(notes, 8000, false);
            using (var conn = Open())
            using (var tx = conn.BeginTransaction(deferred: false))
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "SELECT kind FROM cost_scenario WHERE id=$id";
                cmd.Parameters.AddWithValue("$id", id.ToString("N"));
                var kind = cmd.ExecuteScalar() as string ?? throw new InvalidOperationException("保存データが見つかりません。");
                var json = CostScenarioJson(kind, data);
                RequireCostLinks(cmd, projectId, ankenId);
                cmd.Parameters.Clear();
                cmd.CommandText = "UPDATE cost_scenario SET name=$n,notes=$notes,part_number=$pn,project_id=$p,anken_id=$a,data=$d,"
                    + "updated_at=$at,revision=revision+1 WHERE id=$id AND revision=$rev";
                cmd.Parameters.AddWithValue("$id", id.ToString("N"));
                cmd.Parameters.AddWithValue("$rev", expectedRevision);
                cmd.Parameters.AddWithValue("$n", checkedName);
                cmd.Parameters.AddWithValue("$notes", checkedNotes);
                cmd.Parameters.AddWithValue("$pn", data.PartNumberFor(kind));
                cmd.Parameters.AddWithValue("$p", (object?)projectId?.ToString("N") ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$a", (object?)ankenId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$d", json);
                cmd.Parameters.AddWithValue("$at", now.ToString("O", CultureInfo.InvariantCulture));
                if (cmd.ExecuteNonQuery() != 1)
                    throw new InvalidOperationException("保存データが他の画面で更新されたか、見つかりません。読み直してから保存してください。");
                tx.Commit();
            }
            return GetCostScenario(id)!;
        }

        /// <summary>削除する（取り消せない。画面で確認してから呼ぶ）。他の画面で更新されていたら拒否する。</summary>
        public void DeleteCostScenario(Guid id, long expectedRevision)
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "DELETE FROM cost_scenario WHERE id=$id AND revision=$rev";
                cmd.Parameters.AddWithValue("$id", id.ToString("N"));
                cmd.Parameters.AddWithValue("$rev", expectedRevision);
                if (cmd.ExecuteNonQuery() != 1)
                    throw new InvalidOperationException("保存データが他の画面で更新されたか、見つかりません。読み直してください。");
            }
        }

        private static string CostScenarioJson(string kind, CostScenarioData data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            var json = CostJson.Serialize(data.Normalize(kind));
            if (json.Length > CostJson.MaximumLength) throw new InvalidOperationException("保存データが大きすぎます。");
            return json;
        }

        private static void RequireCostLinks(SqliteCommand cmd, Guid? projectId, long? ankenId)
        {
            if (projectId.HasValue)
            {
                cmd.Parameters.Clear();
                cmd.CommandText = "SELECT COUNT(*) FROM sales_project WHERE id=$p";
                cmd.Parameters.AddWithValue("$p", projectId.Value.ToString("N"));
                if (Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) == 0) throw new InvalidOperationException("営業案件が見つかりません。");
            }
            if (ankenId.HasValue)
            {
                cmd.Parameters.Clear();
                cmd.CommandText = "SELECT COUNT(*) FROM anken WHERE id=$a";
                cmd.Parameters.AddWithValue("$a", ankenId.Value);
                if (Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) == 0) throw new InvalidOperationException("見積が見つかりません。");
            }
        }

        private static CostScenario ReadCostScenario(SqliteDataReader reader)
        {
            var kind = reader.GetString(1);
            CostScenarioData data;
            var damaged = false;
            try { data = CostJson.Deserialize<CostScenarioData>(reader.GetString(7)).Normalize(kind); }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                // 壊れた保存データでも一覧からは消さない（削除できるようにする）。中身は空として扱い、開けないことを示す。
                data = new CostScenarioData();
                damaged = true;
            }
            return new CostScenario
            {
                Id = Guid.ParseExact(reader.GetString(0), "N"),
                Kind = kind,
                Name = reader.GetString(2),
                Notes = reader.GetString(3),
                PartNumber = reader.GetString(4),
                ProjectId = reader.IsDBNull(5) ? (Guid?)null : Guid.ParseExact(reader.GetString(5), "N"),
                AnkenId = reader.IsDBNull(6) ? (long?)null : reader.GetInt64(6),
                Data = data,
                IsDamaged = damaged,
                Revision = reader.GetInt64(8),
                CreatedAt = DateTimeOffset.ParseExact(reader.GetString(9), "O", CultureInfo.InvariantCulture),
                UpdatedAt = DateTimeOffset.ParseExact(reader.GetString(10), "O", CultureInfo.InvariantCulture),
            };
        }
    }
}
