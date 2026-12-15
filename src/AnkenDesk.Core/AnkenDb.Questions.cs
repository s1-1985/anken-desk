using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace AnkenDesk.Core
{
    /// <summary>営業案件の確認事項（DECISIONS 12の非AI部分、PROJECT_QUESTIONS.md）。schema 19。</summary>
    public sealed partial class AnkenDb
    {
        private const string QuestionSelect =
            "SELECT q.id,q.project_id,q.question,q.ask_to,q.due_date,q.answer,q.answered_on,q.state,q.revision,q.created_at,q.updated_at,p.name,IFNULL(c.name,'') "
            + "FROM sales_project_question q JOIN sales_project p ON p.id=q.project_id LEFT JOIN customer c ON c.id=p.customer_id";

        /// <summary>確認事項を足す。</summary>
        public ProjectQuestion AddProjectQuestion(Guid projectId, ProjectQuestionInput input, DateTimeOffset now)
        {
            var clean = CleanQuestion(input);
            long id;
            using (var conn = Open())
            using (var tx = conn.BeginTransaction(deferred: false))
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "SELECT COUNT(*) FROM sales_project WHERE id=$p";
                    cmd.Parameters.AddWithValue("$p", projectId.ToString("N"));
                    if (Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) == 0) throw new InvalidOperationException("営業案件が見つかりません。");
                }
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "INSERT INTO sales_project_question(project_id,question,ask_to,due_date,answer,answered_on,state,revision,created_at,updated_at) "
                        + "VALUES($p,$q,$to,$due,$a,$on,$s,1,$now,$now); SELECT last_insert_rowid()";
                    cmd.Parameters.AddWithValue("$p", projectId.ToString("N"));
                    BindQuestion(cmd, clean);
                    cmd.Parameters.AddWithValue("$now", Utc(now));
                    id = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
                }
                tx.Commit();
            }
            return GetProjectQuestion(id) ?? throw new InvalidOperationException("足した確認事項を読み直せませんでした。");
        }

        /// <summary>
        /// 確認事項を直す（回答・状態の変更も含む）。画面で開いた版（expectedRevision）が今の版でなければ、
        /// ほかの画面の変更を上書きしないよう拒否する。
        /// </summary>
        public ProjectQuestion UpdateProjectQuestion(long id, long expectedRevision, ProjectQuestionInput input, DateTimeOffset now)
        {
            var clean = CleanQuestion(input);
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE sales_project_question SET question=$q,ask_to=$to,due_date=$due,answer=$a,answered_on=$on,state=$s,"
                    + "revision=revision+1,updated_at=$now WHERE id=$id AND revision=$rev";
                BindQuestion(cmd, clean);
                cmd.Parameters.AddWithValue("$now", Utc(now));
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$rev", expectedRevision);
                if (cmd.ExecuteNonQuery() != 1)
                    throw new InvalidOperationException("確認事項がほかの画面で直されたか、見つかりません。読み直してから、もう一度直してください。");
            }
            return GetProjectQuestion(id)!;
        }

        public ProjectQuestion? GetProjectQuestion(long id)
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = QuestionSelect + " WHERE q.id=$id";
                cmd.Parameters.AddWithValue("$id", id);
                using (var reader = cmd.ExecuteReader()) return reader.Read() ? ReadQuestion(reader) : null;
            }
        }

        /// <summary>
        /// 案件の確認事項。並びは、未回答（期限の近い順、期限なしは後ろ、同じなら古い順）を先に、
        /// 回答済み・不要は新しく直したものから。
        /// </summary>
        public IReadOnlyList<ProjectQuestion> ListProjectQuestions(Guid projectId)
        {
            var list = new List<ProjectQuestion>();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = QuestionSelect + " WHERE q.project_id=$p";
                cmd.Parameters.AddWithValue("$p", projectId.ToString("N"));
                using (var reader = cmd.ExecuteReader()) while (reader.Read()) list.Add(ReadQuestion(reader));
            }
            var open = list.Where(q => q.State == ProjectQuestionState.Open)
                .OrderBy(q => q.DueDate.HasValue ? 0 : 1).ThenBy(q => q.DueDate).ThenBy(q => q.Id);
            var closed = list.Where(q => q.State != ProjectQuestionState.Open)
                .OrderByDescending(q => q.UpdatedAt).ThenByDescending(q => q.Id);
            return open.Concat(closed).ToList();
        }

        /// <summary>
        /// 回答期限を過ぎた未回答の確認事項（ホームの知らせ用）。完了した営業案件のものは除く。期限の古い順。
        /// 期限の日そのものは、まだ過ぎていない扱い。
        /// </summary>
        public IReadOnlyList<ProjectQuestion> ListOverdueProjectQuestions(DateTime today)
        {
            var list = new List<ProjectQuestion>();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = QuestionSelect + " WHERE q.state='open' AND q.due_date<>'' AND q.due_date<$today AND p.is_closed=0 ORDER BY q.due_date, q.id";
                cmd.Parameters.AddWithValue("$today", today.Date.ToString(DateFormat, CultureInfo.InvariantCulture));
                using (var reader = cmd.ExecuteReader()) while (reader.Read()) list.Add(ReadQuestion(reader));
            }
            return list;
        }

        private static ProjectQuestion ReadQuestion(SqliteDataReader reader) => new ProjectQuestion
        {
            Id = reader.GetInt64(0),
            ProjectId = Guid.ParseExact(reader.GetString(1), "N"),
            Question = reader.GetString(2),
            AskTo = reader.GetString(3),
            DueDate = ParseQuestionDate(reader.GetString(4)),
            Answer = reader.GetString(5),
            AnsweredOn = ParseQuestionDate(reader.GetString(6)),
            State = ProjectQuestion.Parse(reader.GetString(7)),
            Revision = reader.GetInt64(8),
            CreatedAt = ParseUtc(reader.GetString(9)),
            UpdatedAt = ParseUtc(reader.GetString(10)),
            ProjectName = reader.GetString(11),
            CustomerName = reader.GetString(12),
        };

        private static DateTime? ParseQuestionDate(string value)
            => value.Length == 0 ? (DateTime?)null : DateTime.ParseExact(value, DateFormat, CultureInfo.InvariantCulture);

        private static string StoreQuestionDate(DateTime? value)
            => value.HasValue ? value.Value.Date.ToString(DateFormat, CultureInfo.InvariantCulture) : "";

        private static void BindQuestion(SqliteCommand cmd, ProjectQuestionInput clean)
        {
            cmd.Parameters.AddWithValue("$q", clean.Question);
            cmd.Parameters.AddWithValue("$to", clean.AskTo);
            cmd.Parameters.AddWithValue("$due", StoreQuestionDate(clean.DueDate));
            cmd.Parameters.AddWithValue("$a", clean.Answer);
            cmd.Parameters.AddWithValue("$on", StoreQuestionDate(clean.AnsweredOn));
            cmd.Parameters.AddWithValue("$s", ProjectQuestion.Store(clean.State));
        }

        // 入力を確かめ、保存する形に整える。回答済みには回答と回答日が要る。回答済み以外では回答日を持たない。
        private static ProjectQuestionInput CleanQuestion(ProjectQuestionInput input)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            var question = Normalize(input.Question);
            var askTo = (input.AskTo ?? "").Trim();
            var answer = Normalize(input.Answer);
            if (question.Trim().Length == 0) throw new ArgumentException("確かめることを入れてください。");
            if (question.Length > ProjectQuestion.MaxQuestion) throw new ArgumentException("確かめることは" + ProjectQuestion.MaxQuestion + "文字以内にしてください。");
            if (askTo.Length > ProjectQuestion.MaxAskTo) throw new ArgumentException("「誰に」は" + ProjectQuestion.MaxAskTo + "文字以内にしてください。");
            if (answer.Length > ProjectQuestion.MaxAnswer) throw new ArgumentException("回答は" + ProjectQuestion.MaxAnswer + "文字以内にしてください。");
            if (!Enum.IsDefined(typeof(ProjectQuestionState), input.State)) throw new ArgumentException("状態を選んでください。");
            var answered = input.State == ProjectQuestionState.Answered;
            if (answered && answer.Trim().Length == 0) throw new ArgumentException("回答済みにするには、回答を入れてください。");
            if (answered && !input.AnsweredOn.HasValue) throw new ArgumentException("回答済みにするには、回答日を入れてください。");
            return new ProjectQuestionInput
            {
                Question = question.Trim(),
                AskTo = askTo,
                DueDate = input.DueDate?.Date,
                Answer = answer.Trim(),
                AnsweredOn = answered ? input.AnsweredOn!.Value.Date : (DateTime?)null,
                State = input.State,
            };
        }
    }
}
