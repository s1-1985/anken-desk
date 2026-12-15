using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>営業案件の確認事項（DECISIONS 12の非AI部分、PROJECT_QUESTIONS.md）。ダミーの案件・相手だけを使う。</summary>
    public sealed class ProjectQuestionTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.FromHours(9));
        private static readonly DateTime Today = new DateTime(2026, 12, 15);

        private static ProjectQuestionInput Ask(string question, DateTime? due = null, string askTo = "ダミー購買課")
            => new ProjectQuestionInput { Question = question, AskTo = askTo, DueDate = due };

        [Fact]
        public void Questions_are_added_answered_and_listed_open_first_by_due_date()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var p = db.AddSalesProject("ダミー案件", "見積", "", Now);
                var later = db.AddProjectQuestion(p.Id, Ask("ダミー年間数量", Today.AddDays(5)), Now);
                var none = db.AddProjectQuestion(p.Id, Ask("ダミー梱包仕様"), Now);
                var soon = db.AddProjectQuestion(p.Id, Ask("ダミー材質の指定", Today.AddDays(1)), Now);
                Assert.Equal(ProjectQuestionState.Open, later.State);
                Assert.Equal(1, later.Revision);
                Assert.Equal("ダミー案件", later.ProjectName);

                var answer = new ProjectQuestionInput
                {
                    Question = "ダミー年間数量", AskTo = "ダミー購買課", DueDate = Today.AddDays(5),
                    Answer = "年間ダミー数量で確定", AnsweredOn = Today, State = ProjectQuestionState.Answered,
                };
                var answered = db.UpdateProjectQuestion(later.Id, later.Revision, answer, Now.AddHours(1));
                Assert.Equal(ProjectQuestionState.Answered, answered.State);
                Assert.Equal(Today, answered.AnsweredOn);
                Assert.Equal(2, answered.Revision);

                // 未回答（期限の近い順、期限なしは後ろ）→ 回答済み・不要
                Assert.Equal(new[] { soon.Id, none.Id, later.Id }, db.ListProjectQuestions(p.Id).Select(q => q.Id));
                Assert.Empty(db.ListProjectQuestions(db.AddSalesProject("別のダミー案件", "見積", "", Now).Id));
            }
        }

        [Fact]
        public void Answered_needs_an_answer_and_a_date_and_other_states_drop_the_date()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var p = db.AddSalesProject("ダミー案件", "見積", "", Now);
                Assert.Throws<ArgumentException>(() => db.AddProjectQuestion(p.Id, Ask("  "), Now));
                Assert.Throws<ArgumentException>(() => db.AddProjectQuestion(p.Id, Ask(new string('x', ProjectQuestion.MaxQuestion + 1)), Now));
                Assert.Throws<InvalidOperationException>(() => db.AddProjectQuestion(Guid.NewGuid(), Ask("ダミー"), Now)); // 無い案件

                var q = db.AddProjectQuestion(p.Id, Ask("ダミー納入場所"), Now);
                Assert.Throws<ArgumentException>(() => db.UpdateProjectQuestion(q.Id, q.Revision,
                    new ProjectQuestionInput { Question = "ダミー納入場所", AnsweredOn = Today, State = ProjectQuestionState.Answered }, Now)); // 回答が無い
                Assert.Throws<ArgumentException>(() => db.UpdateProjectQuestion(q.Id, q.Revision,
                    new ProjectQuestionInput { Question = "ダミー納入場所", Answer = "ダミー工場", State = ProjectQuestionState.Answered }, Now)); // 回答日が無い

                // 不要にすると回答日は持たない（回答の文は残す）
                var dropped = db.UpdateProjectQuestion(q.Id, q.Revision,
                    new ProjectQuestionInput { Question = "ダミー納入場所", Answer = "仕様変更で不要", AnsweredOn = Today, State = ProjectQuestionState.Dropped }, Now);
                Assert.Equal(ProjectQuestionState.Dropped, dropped.State);
                Assert.Null(dropped.AnsweredOn);
                Assert.Equal("仕様変更で不要", dropped.Answer);
                Assert.Equal("－ 不要", dropped.StateText(Today));
            }
        }

        [Fact]
        public void Edits_from_a_stale_screen_are_rejected()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var p = db.AddSalesProject("ダミー案件", "見積", "", Now);
                var q = db.AddProjectQuestion(p.Id, Ask("ダミー表面処理"), Now);
                db.UpdateProjectQuestion(q.Id, q.Revision, Ask("ダミー表面処理（色も）"), Now.AddMinutes(1));
                Assert.Throws<InvalidOperationException>(() => db.UpdateProjectQuestion(q.Id, q.Revision, Ask("古い画面から"), Now.AddMinutes(2)));
                Assert.Equal("ダミー表面処理（色も）", db.GetProjectQuestion(q.Id)!.Question);
            }
        }

        [Fact]
        public void Overdue_list_has_only_open_questions_past_due_on_open_projects()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var p = db.AddSalesProject("ダミー案件", "見積", "", Now);
                var old = db.AddProjectQuestion(p.Id, Ask("ダミー過ぎた2", Today.AddDays(-5)), Now);
                var past = db.AddProjectQuestion(p.Id, Ask("ダミー過ぎた1", Today.AddDays(-1)), Now);
                db.AddProjectQuestion(p.Id, Ask("ダミー本日期限", Today), Now);
                db.AddProjectQuestion(p.Id, Ask("ダミー期限なし"), Now);
                var done = db.AddProjectQuestion(p.Id, Ask("ダミー回答済み", Today.AddDays(-3)), Now);
                db.UpdateProjectQuestion(done.Id, done.Revision, new ProjectQuestionInput
                    { Question = "ダミー回答済み", DueDate = Today.AddDays(-3), Answer = "済み", AnsweredOn = Today, State = ProjectQuestionState.Answered }, Now);
                var drop = db.AddProjectQuestion(p.Id, Ask("ダミー不要", Today.AddDays(-3)), Now);
                db.UpdateProjectQuestion(drop.Id, drop.Revision, new ProjectQuestionInput
                    { Question = "ダミー不要", DueDate = Today.AddDays(-3), State = ProjectQuestionState.Dropped }, Now);

                var closed = db.AddSalesProject("完了したダミー案件", "見積", "", Now);
                db.AddProjectQuestion(closed.Id, Ask("完了案件の残り", Today.AddDays(-2)), Now);
                db.CloseSalesProject(closed.Id, db.GetSalesProject(closed.Id)!.Revision, ProjectOutcomes.All[0], "", "", Now);

                var overdue = db.ListOverdueProjectQuestions(Today);
                Assert.Equal(new[] { old.Id, past.Id }, overdue.Select(q => q.Id));
                Assert.Equal("▲ 未回答 超過5日", overdue[0].StateText(Today));
                Assert.True(overdue[1].IsOverdue(Today));
                Assert.Equal("● 未回答 本日期限", db.ListProjectQuestions(p.Id).Single(q => q.Question == "ダミー本日期限").StateText(Today));
            }
        }

        [Fact]
        public void A_schema_18_database_migrates_and_backups_take_schema_19()
        {
            using (var t = new TempDir())
            {
                var dbPath = Path.Combine(t.Path, "a.db");
                Guid id;
                using (var db = new AnkenDb(dbPath)) id = db.AddSalesProject("ダミー案件", "見積", "", Now).Id;
                Execute(dbPath, "DROP TABLE sales_project_question; PRAGMA user_version=18");
                using (var db = new AnkenDb(dbPath))
                {
                    Assert.NotNull(db.LastMigrationBackupPath);
                    Assert.Empty(db.ListProjectQuestions(id));
                    db.AddProjectQuestion(id, Ask("ダミー"), Now);
                }
                Assert.Equal(19L, Scalar(dbPath, "PRAGMA user_version"));
                using (var db = new AnkenDb(dbPath)) Assert.Single(db.ListProjectQuestions(id));
            }
        }

        private static void Execute(string path, string sql)
        {
            using (var conn = new SqliteConnection("Data Source=" + path + ";Pooling=False"))
            {
                conn.Open();
                using (var cmd = conn.CreateCommand()) { cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
            }
        }

        private static object? Scalar(string path, string sql)
        {
            using (var conn = new SqliteConnection("Data Source=" + path + ";Pooling=False"))
            {
                conn.Open();
                using (var cmd = conn.CreateCommand()) { cmd.CommandText = sql; return cmd.ExecuteScalar(); }
            }
        }
    }
}
