using System;
using System.IO;
using System.Linq;
using AnkenDesk.Core;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>営業案件の完了・再開と、結果・理由・教訓の記録（schema 13）。ダミーデータのみ。</summary>
    public class ProjectClosureTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.FromHours(9));

        [Fact]
        public void Closing_records_outcome_reason_and_lesson_and_reopening_keeps_the_history()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var top = db.AddSalesProject("ダミー親", "見積依頼", "", Now);
                var child = db.AddSalesProject("ダミー子", "価格", "", null, top.Id, null, Now);

                db.CloseSalesProject(top.Id, top.Revision, ProjectOutcomes.NotAchieved, " ダミーの理由 ", "ダミーの教訓", Now);
                var closed = db.GetSalesProject(top.Id)!;
                Assert.True(closed.IsClosed);
                Assert.Equal(top.Revision + 1, closed.Revision);
                Assert.False(db.GetSalesProject(child.Id)!.IsClosed); // 中の案件は進行中のまま

                db.ReopenSalesProject(closed.Id, closed.Revision, "ダミーの再開理由", Now.AddDays(1));
                var reopened = db.GetSalesProject(top.Id)!;
                Assert.False(reopened.IsClosed);
                db.CloseSalesProject(reopened.Id, reopened.Revision, ProjectOutcomes.Achieved, "", "", Now.AddDays(2));

                var events = db.ListProjectEvents(top.Id);
                Assert.Equal(new[] { "close", "reopen", "close" }, events.Select(e => e.Action).ToArray()); // 新しい順
                Assert.Equal(ProjectOutcomes.Achieved, events[0].Outcome);
                Assert.Equal("ダミーの再開理由", events[1].Reason);
                Assert.Equal("", events[1].Outcome);
                Assert.Equal(ProjectOutcomes.NotAchieved, events[2].Outcome);
                Assert.Equal("ダミーの理由", events[2].Reason);
                Assert.Equal("ダミーの教訓", events[2].Lesson);
                Assert.Equal(Now, events[2].At);
                Assert.Empty(db.ListProjectEvents(child.Id));
            }
        }

        [Fact]
        public void Close_and_reopen_reject_stale_revisions_wrong_states_and_unknown_outcomes_without_recording()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var p = db.AddSalesProject("ダミー", "見積依頼", "", Now);
                Assert.Throws<ArgumentException>(() => db.CloseSalesProject(p.Id, p.Revision, "勝手な結果", "", "", Now));
                Assert.Throws<ArgumentException>(() => db.CloseSalesProject(p.Id, p.Revision, ProjectOutcomes.Other, new string('x', 8001), "", Now));
                Assert.Throws<InvalidOperationException>(() => db.ReopenSalesProject(p.Id, p.Revision, "", Now)); // 進行中は再開できない
                Assert.Throws<InvalidOperationException>(() => db.CloseSalesProject(p.Id, p.Revision + 5, ProjectOutcomes.Other, "", "", Now));
                Assert.Throws<InvalidOperationException>(() => db.CloseSalesProject(Guid.NewGuid(), 1, ProjectOutcomes.Other, "", "", Now));
                Assert.Empty(db.ListProjectEvents(p.Id));
                Assert.False(db.GetSalesProject(p.Id)!.IsClosed);

                db.CloseSalesProject(p.Id, p.Revision, ProjectOutcomes.Dropped, "", "", Now);
                var closed = db.GetSalesProject(p.Id)!;
                Assert.Throws<InvalidOperationException>(() => db.CloseSalesProject(closed.Id, closed.Revision, ProjectOutcomes.Other, "", "", Now));
                Assert.Single(db.ListProjectEvents(p.Id));
            }
        }

        [Fact]
        public void Saving_with_the_closed_flag_changed_records_a_close_or_reopen_without_outcome()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var p = db.AddSalesProject("ダミー", "見積依頼", "", Now);
                db.UpdateSalesProject(p.Id, p.Revision, "ダミー2", p.Kind, "", false, null, null, Now); // 状態は変わらない
                Assert.Empty(db.ListProjectEvents(p.Id));

                var a = db.GetSalesProject(p.Id)!;
                db.UpdateSalesProject(a.Id, a.Revision, a.Name, a.Kind, "", true, null, null, Now);
                var b = db.GetSalesProject(p.Id)!;
                db.UpdateSalesProject(b.Id, b.Revision, b.Name, b.Kind, "", false, Now); // 古い版の保存でも記録する
                var events = db.ListProjectEvents(p.Id);
                Assert.Equal(new[] { "reopen", "close" }, events.Select(e => e.Action).ToArray());
                Assert.All(events, e => Assert.Equal("", e.Outcome));
                Assert.Equal("（結果の記録なし）", events[1].OutcomeText);

                // 競合で拒否された保存は、記録も残さない
                Assert.Throws<InvalidOperationException>(() => db.UpdateSalesProject(b.Id, b.Revision, b.Name, b.Kind, "", true, null, null, Now));
                Assert.Throws<InvalidOperationException>(() => db.UpdateSalesProject(b.Id, b.Revision, b.Name, b.Kind, "", true, Now));
                Assert.Equal(2, db.ListProjectEvents(p.Id).Count);
            }
        }

        [Fact]
        public void A_schema_12_database_and_backup_upgrade_to_13_without_inventing_history()
        {
            using (var t = new TempDir())
            {
                var workspace = Directory.CreateDirectory(Path.Combine(t.Path, "work")).FullName;
                var dbPath = Path.Combine(t.Path, "app", "anken.db");
                var backups = Directory.CreateDirectory(Path.Combine(t.Path, "backups")).FullName;
                var restores = Directory.CreateDirectory(Path.Combine(t.Path, "restores")).FullName;
                Guid closedId;
                using (var db = new AnkenDb(dbPath))
                {
                    db.SetSetting("workspace_root", workspace);
                    var p = db.AddSalesProject("ダミー完了済み", "見積依頼", "", Now);
                    db.UpdateSalesProject(p.Id, p.Revision, p.Name, p.Kind, "", true, Now);
                    closedId = p.Id;
                }

                // schema 12の形に戻す（13で足した表を外す）
                Execute(dbPath, "DROP TABLE sales_project_event; PRAGMA user_version=12;");
                var package = WorkspaceBackup.Create(dbPath, workspace, Path.Combine(t.Path, "app", "mail-staging"), backups, Now);
                Assert.Equal(12, WorkspaceBackup.Verify(package).Schema);

                using (var db = new AnkenDb(dbPath))
                {
                    Assert.True(db.GetSalesProject(closedId)!.IsClosed);
                    Assert.Empty(db.ListProjectEvents(closedId)); // 移行前の完了の記録は作らない
                    var closed = db.GetSalesProject(closedId)!;
                    db.ReopenSalesProject(closed.Id, closed.Revision, "", Now);
                    Assert.Single(db.ListProjectEvents(closedId));
                }
                Assert.Equal(18L, Scalar(dbPath, "PRAGMA user_version"));

                var result = WorkspaceBackup.Restore(package, restores, "restored");
                var restoredDb = Path.Combine(result.DataDirectory, "anken.db");
                using (var db = new AnkenDb(restoredDb)) Assert.Empty(db.ListProjectEvents(closedId));
                Assert.Equal(18L, Scalar(restoredDb, "PRAGMA user_version"));
            }
        }

        [Fact]
        public void Outcome_stats_count_closed_projects_by_customer_and_kind_and_filter_by_close_date()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var a = db.AddClient("ダミーA社　試作");
                var b = db.AddClient("ダミーB社　量産");
                SalesProject Close(string name, string kind, long? customer, Guid? parent, string outcome, DateTimeOffset at)
                {
                    var p = db.AddSalesProject(name, kind, "", customer, parent, null, Now);
                    db.CloseSalesProject(p.Id, p.Revision, outcome, "理由:" + name, "教訓:" + name, at);
                    return p;
                }

                var top = Close("ダミー親", "見積依頼", a.CustomerId, null, ProjectOutcomes.Achieved, Now);
                Close("ダミー子", "価格", null, top.Id, ProjectOutcomes.NotAchieved, Now.AddDays(-1));
                Close("ダミーB", "見積依頼", b.CustomerId, null, ProjectOutcomes.NotAchieved, Now.AddDays(-400));
                Close("ダミー見送り", "納期", a.CustomerId, null, ProjectOutcomes.Dropped, Now.AddDays(-2));
                db.AddSalesProject("ダミー進行中", "見積依頼", "", a.CustomerId, null, null, Now); // 進行中は数えない
                var reopened = Close("ダミー再開", "見積依頼", a.CustomerId, null, ProjectOutcomes.Achieved, Now.AddDays(-3));
                var r = db.GetSalesProject(reopened.Id)!;
                db.ReopenSalesProject(r.Id, r.Revision, "", Now); // 再開したら数えない
                var old = db.AddSalesProject("ダミー記録なし", "その他", "", null, null, null, Now);
                db.UpdateSalesProject(old.Id, old.Revision, old.Name, old.Kind, "", true, Now.AddHours(-1)); // 結果を記録せずに完了

                var all = ProjectOutcomeStats.Compute(db.ListSalesProjects(), db.ListAllProjectEvents(), null, null);
                Assert.Equal(5, all.Overall.Total);
                Assert.Equal(1, all.Overall.Achieved);
                Assert.Equal(2, all.Overall.NotAchieved);
                Assert.Equal(1, all.Overall.Dropped);
                Assert.Equal(1, all.Overall.NoRecord);
                Assert.Equal(33.3m, all.Overall.AchievedRate); // 1 ÷（1＋2）
                var companyA = all.ByCustomer.Single(x => x.Label == "ダミーA社");
                Assert.Equal(3, companyA.Total); // 中の案件も親と同じ得意先で数える
                Assert.Equal(50.0m, companyA.AchievedRate);
                Assert.Equal(1, all.ByCustomer.Single(x => x.Label == "得意先未設定").NoRecord);
                Assert.Equal(2, all.ByKind.Single(x => x.Label == "見積依頼").Total);
                Assert.Null(all.ByKind.Single(x => x.Label == "納期").AchievedRate); // 成立・不成立が無ければ率は出さない

                var child = all.Closed.Single(c => c.Path == "ダミー親 ＞ ダミー子");
                Assert.Equal("理由:ダミー子", child.Reason);
                Assert.Equal("教訓:ダミー子", child.Lesson);
                Assert.Equal(ProjectOutcomes.NotAchieved, child.Outcome);
                Assert.Equal(new[] { "ダミー親", "ダミー記録なし", "ダミー親 ＞ ダミー子", "ダミー見送り", "ダミーB" },
                    all.Closed.Select(c => c.Path).ToArray()); // 完了日の新しい順（記録なしの完了も日付はある）

                var recent = ProjectOutcomeStats.Compute(db.ListSalesProjects(), db.ListAllProjectEvents(), Now.Date.AddDays(-30), Now.Date);
                Assert.Equal(4, recent.Overall.Total); // 400日前のダミーBは外れる
                Assert.DoesNotContain(recent.Closed, c => c.Project.Name == "ダミーB");
            }
        }

        private static void Execute(string path, string sql)
        {
            using (var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
            {
                conn.Open();
                using (var cmd = conn.CreateCommand()) { cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
            }
        }

        private static object? Scalar(string path, string sql)
        {
            using (var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
            {
                conn.Open();
                using (var cmd = conn.CreateCommand()) { cmd.CommandText = sql; return cmd.ExecuteScalar(); }
            }
        }
    }
}
