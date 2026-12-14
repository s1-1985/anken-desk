using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace AnkenDesk.Core
{
    // 案件の目的・戦略・制約の変更の履歴（DECISIONS.md 21、schema 15）。
    public sealed partial class AnkenDb
    {
        /// <summary>案件の目的・戦略・制約の変更の履歴（新しい順）。</summary>
        public IReadOnlyList<ProjectPolicyChange> ListPolicyChanges(Guid projectId)
        {
            var result = new List<ProjectPolicyChange>();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT id,project_id,field,old_text,new_text,reason,at FROM sales_project_policy_change WHERE project_id=$p ORDER BY id DESC";
                cmd.Parameters.AddWithValue("$p", projectId.ToString("N"));
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        result.Add(new ProjectPolicyChange
                        {
                            Id = reader.GetInt64(0),
                            ProjectId = Guid.ParseExact(reader.GetString(1), "N"),
                            Field = reader.GetString(2),
                            OldText = reader.GetString(3),
                            NewText = reader.GetString(4),
                            Reason = reader.GetString(5),
                            At = DateTimeOffset.Parse(reader.GetString(6), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                        });
                    }
                }
            }
            return result;
        }

        // 今の目的・戦略・制約。案件が無ければnull。
        private static ProjectPolicyTexts? ReadPolicyTexts(SqliteCommand cmd, Guid id)
        {
            cmd.Parameters.Clear();
            cmd.CommandText = "SELECT purpose,strategy,constraint_text FROM sales_project WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", id.ToString("N"));
            using (var reader = cmd.ExecuteReader())
                return reader.Read() ? new ProjectPolicyTexts(reader.GetString(0), reader.GetString(1), reader.GetString(2)) : null;
        }

        // 変わった欄だけ、1件ずつ履歴に残す。呼び出し側のトランザクションの中で使う。
        private static void RecordPolicyChanges(SqliteCommand cmd, Guid id, ProjectPolicyTexts before, ProjectPolicyTexts after, string reason, DateTimeOffset now)
        {
            Record(cmd, id, ProjectPolicy.Purpose, before.Purpose, after.Purpose, reason, now);
            Record(cmd, id, ProjectPolicy.Strategy, before.Strategy, after.Strategy, reason, now);
            Record(cmd, id, ProjectPolicy.Constraints, before.Constraints, after.Constraints, reason, now);
        }

        private static void Record(SqliteCommand cmd, Guid id, string field, string before, string after, string reason, DateTimeOffset now)
        {
            if (string.Equals(before, after, StringComparison.Ordinal)) return;
            cmd.Parameters.Clear();
            cmd.CommandText = "INSERT INTO sales_project_policy_change(project_id,field,old_text,new_text,reason,at) VALUES($p,$f,$o,$n,$r,$at)";
            cmd.Parameters.AddWithValue("$p", id.ToString("N"));
            cmd.Parameters.AddWithValue("$f", field);
            cmd.Parameters.AddWithValue("$o", before);
            cmd.Parameters.AddWithValue("$n", after);
            cmd.Parameters.AddWithValue("$r", reason);
            cmd.Parameters.AddWithValue("$at", now.ToString("O", CultureInfo.InvariantCulture));
            cmd.ExecuteNonQuery();
        }
    }
}
