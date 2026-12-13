using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace AnkenDesk.Core
{
    // 営業案件の完了・再開と、その結果・理由・教訓（DECISIONS.md 14、schema 13）。
    public sealed partial class AnkenDb
    {
        /// <summary>
        /// 営業案件を完了にし、結果・理由・教訓を記録する。中の案件は変えない（進行中のまま）。
        /// 完了済み、または他の画面で更新されていたら拒否する。
        /// </summary>
        public void CloseSalesProject(Guid id, long expectedRevision, string outcome, string reason, string lesson, DateTimeOffset now)
        {
            if (!ProjectOutcomes.IsValid(outcome)) throw new ArgumentException("結果を選んでください。");
            var checkedReason = ProjectText(reason, 8000, false);
            var checkedLesson = ProjectText(lesson, 8000, false);
            ChangeClosed(id, expectedRevision, true, outcome, checkedReason, checkedLesson, now);
        }

        /// <summary>完了した営業案件を再開し、理由を記録する。前の完了の記録は消さない。</summary>
        public void ReopenSalesProject(Guid id, long expectedRevision, string reason, DateTimeOffset now)
            => ChangeClosed(id, expectedRevision, false, "", ProjectText(reason, 8000, false), "", now);

        /// <summary>営業案件の完了・再開の記録（新しい順）。</summary>
        public IReadOnlyList<ProjectEvent> ListProjectEvents(Guid projectId) => ReadProjectEvents(projectId);

        /// <summary>全案件の完了・再開の記録（新しい順）。結果の集計に使う。</summary>
        public IReadOnlyList<ProjectEvent> ListAllProjectEvents() => ReadProjectEvents(null);

        private IReadOnlyList<ProjectEvent> ReadProjectEvents(Guid? projectId)
        {
            var result = new List<ProjectEvent>();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT id,project_id,action,outcome,reason,lesson,at FROM sales_project_event"
                    + (projectId.HasValue ? " WHERE project_id=$p" : "") + " ORDER BY id DESC";
                if (projectId.HasValue) cmd.Parameters.AddWithValue("$p", projectId.Value.ToString("N"));
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        result.Add(new ProjectEvent
                        {
                            Id = reader.GetInt64(0),
                            ProjectId = Guid.ParseExact(reader.GetString(1), "N"),
                            Action = reader.GetString(2),
                            Outcome = reader.GetString(3),
                            Reason = reader.GetString(4),
                            Lesson = reader.GetString(5),
                            At = DateTimeOffset.Parse(reader.GetString(6), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                        });
                    }
                }
            }

            return result;
        }

        private void ChangeClosed(Guid id, long expectedRevision, bool close, string outcome, string reason, string lesson, DateTimeOffset now)
        {
            using (var conn = Open())
            using (var tx = conn.BeginTransaction(deferred: false))
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE sales_project SET is_closed=$closed,updated_at=$at,revision=revision+1 WHERE id=$id AND revision=$rev AND is_closed=$was";
                cmd.Parameters.AddWithValue("$id", id.ToString("N"));
                cmd.Parameters.AddWithValue("$rev", expectedRevision);
                cmd.Parameters.AddWithValue("$closed", close ? 1 : 0);
                cmd.Parameters.AddWithValue("$was", close ? 0 : 1);
                cmd.Parameters.AddWithValue("$at", now.ToString("O", CultureInfo.InvariantCulture));
                if (cmd.ExecuteNonQuery() != 1)
                {
                    throw new InvalidOperationException(close
                        ? "営業案件が他の画面で更新されたか、すでに完了しています。読み直してから操作してください。"
                        : "営業案件が他の画面で更新されたか、すでに進行中です。読み直してから操作してください。");
                }

                InsertProjectEvent(cmd, id, close, outcome, reason, lesson, now);
                tx.Commit();
            }
        }

        // 完了・再開を1件記録する。呼び出し側のトランザクションの中で使う。
        private static void InsertProjectEvent(SqliteCommand cmd, Guid id, bool close, string outcome, string reason, string lesson, DateTimeOffset now)
        {
            cmd.Parameters.Clear();
            cmd.CommandText = "INSERT INTO sales_project_event(project_id,action,outcome,reason,lesson,at) VALUES($p,$a,$o,$r,$l,$at)";
            cmd.Parameters.AddWithValue("$p", id.ToString("N"));
            cmd.Parameters.AddWithValue("$a", close ? ProjectEvent.Close : ProjectEvent.Reopen);
            cmd.Parameters.AddWithValue("$o", outcome);
            cmd.Parameters.AddWithValue("$r", reason);
            cmd.Parameters.AddWithValue("$l", lesson);
            cmd.Parameters.AddWithValue("$at", now.ToString("O", CultureInfo.InvariantCulture));
            cmd.ExecuteNonQuery();
        }

        // 案件の今の完了状態。案件が無ければnull。
        private static bool? ReadClosed(SqliteCommand cmd, Guid id)
        {
            cmd.Parameters.Clear();
            cmd.CommandText = "SELECT is_closed FROM sales_project WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", id.ToString("N"));
            var value = cmd.ExecuteScalar();
            return value == null || value is DBNull ? (bool?)null : Convert.ToInt64(value, CultureInfo.InvariantCulture) == 1;
        }
    }
}
