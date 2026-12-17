using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace AnkenDesk.Core
{
    public sealed class ProjectPartImportRow
    {
        public int Line { get; }
        public string PartNumber { get; }
        public string PartName { get; }
        public bool AlreadyRegistered { get; }
        public string Status => AlreadyRegistered ? "登録済み" : "追加";

        internal ProjectPartImportRow(int line, string partNumber, string partName, bool alreadyRegistered)
        {
            Line = line;
            PartNumber = partNumber;
            PartName = partName;
            AlreadyRegistered = alreadyRegistered;
        }
    }

    public sealed class ProjectPartImportPlan
    {
        public Guid ProjectId { get; }
        public IReadOnlyList<ProjectPartImportRow> Rows { get; }
        internal long Revision { get; }

        internal ProjectPartImportPlan(Guid projectId, long revision, List<ProjectPartImportRow> rows)
        {
            ProjectId = projectId;
            Revision = revision;
            Rows = rows.AsReadOnly();
        }
    }

    public sealed partial class AnkenDb
    {
        public const int MaxProjectPartImportRows = 500;
        public const int MaxProjectPartImportTextLength = MaxProjectPartImportRows * 310;

        public ProjectPartImportPlan PrepareProjectPartImport(SalesProject project, string text)
        {
            if (project == null) throw new ArgumentNullException(nameof(project));
            if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("品番を貼り付けてください。");
            if (text.Length > MaxProjectPartImportTextLength) throw new ArgumentException("貼り付けた一覧が長すぎます。");
            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            using (var conn = Open())
            using (var tx = conn.BeginTransaction(deferred: true))
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                var existing = ProjectPartImportNumbers(cmd, project.Id, project.Revision);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var rows = new List<ProjectPartImportRow>();
                var first = true;
                for (var i = 0; i < lines.Length; i++)
                {
                    if (string.IsNullOrWhiteSpace(lines[i])) continue;
                    var columns = lines[i].Split('\t');
                    var number = columns[0].Trim();
                    var name = columns.Length > 1 ? columns[1].Trim() : "";
                    if (columns.Length > 2 || number.Length == 0)
                        throw new ArgumentException((i + 1) + "行目は「品番」または「品番と品名」の2列で入力してください。");
                    var header = first && number == "品番" && (columns.Length == 1 || name == "品名");
                    first = false;
                    if (header) continue;
                    if (number.Length > 100 || name.Length > 200 || number.Any(char.IsControl) || name.Any(char.IsControl))
                        throw new ArgumentException((i + 1) + "行目は品番100文字、品名200文字以内の1行で入力してください。");
                    if (rows.Count == MaxProjectPartImportRows)
                        throw new ArgumentException("1回に貼り付けられる品番は" + MaxProjectPartImportRows + "件までです。");
                    if (!seen.Add(number))
                        throw new ArgumentException((i + 1) + "行目の品番「" + number + "」が貼り付け内で重複しています。");
                    rows.Add(new ProjectPartImportRow(i + 1, number, name, existing.Contains(number)));
                }
                if (rows.Count == 0) throw new ArgumentException("品番を貼り付けてください。");
                return new ProjectPartImportPlan(project.Id, project.Revision, rows);
            }
        }

        public int ApplyProjectPartImport(ProjectPartImportPlan plan, DateTimeOffset now)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            using (var conn = Open())
            using (var tx = conn.BeginTransaction(deferred: false))
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                var existing = ProjectPartImportNumbers(cmd, plan.ProjectId, plan.Revision);
                if (plan.Rows.Any(row => row.AlreadyRegistered != existing.Contains(row.PartNumber)))
                    throw new InvalidOperationException("確認後に案件の品番が変わりました。もう一度、登録内容を確認してください。");
                var newRows = plan.Rows.Where(row => !row.AlreadyRegistered).ToList();
                foreach (var row in newRows) InsertProjectPart(cmd, plan.ProjectId, row.PartNumber, row.PartName, now);
                tx.Commit();
                return newRows.Count;
            }
        }

        private static HashSet<string> ProjectPartImportNumbers(SqliteCommand cmd, Guid projectId, long revision)
        {
            cmd.Parameters.AddWithValue("$p", projectId.ToString("N"));
            cmd.Parameters.AddWithValue("$revision", revision);
            cmd.CommandText = "SELECT COUNT(*) FROM sales_project WHERE id=$p AND revision=$revision";
            if (Count(cmd) != 1) throw new InvalidOperationException("案件が見つからないか、案件情報が変わりました。案件を開き直してください。");
            cmd.Parameters.RemoveAt("$revision");
            cmd.CommandText = "SELECT part_number FROM project_part WHERE project_id=$p "
                + "UNION ALL SELECT a.part_number FROM sales_project_anken link JOIN anken a ON a.id=link.anken_id WHERE link.project_id=$p";
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var reader = cmd.ExecuteReader())
                while (reader.Read()) existing.Add(reader.GetString(0).Trim());
            return existing;
        }
    }
}
