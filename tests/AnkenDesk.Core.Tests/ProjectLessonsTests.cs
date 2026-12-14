using System;
using System.IO;
using System.Linq;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>過去の理由・教訓を、同じ得意先・種類の案件で見返す（DECISIONS.md 14）。ダミーデータのみ。</summary>
    public class ProjectLessonsTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.FromHours(9));

        [Fact]
        public void Related_lists_close_records_with_text_by_customer_or_kind_best_match_first_and_excludes_the_current_project()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var a = db.AddClient("ダミーA社　試作").CustomerId;
                var b = db.AddClient("ダミーB社　量産").CustomerId;
                var current = db.AddSalesProject("ダミー 現在", "価格", "", a, null, null, Now);

                void Close(string name, string kind, long? customer, string reason, string lesson, int day)
                {
                    var p = db.AddSalesProject(name, kind, "", customer, null, null, Now);
                    db.CloseSalesProject(p.Id, p.Revision, ProjectOutcomes.NotAchieved, reason, lesson, Now.AddDays(day));
                }

                Close("ダミー 同社・別種類", "納期", a, "", "ダミー教訓1", 1);
                Close("ダミー 別社・同種類", "価格", b, "ダミー理由2", "", 2);
                Close("ダミー 同社・同種類", "価格", a, "", "ダミー教訓3", 0);
                Close("ダミー 別社・別種類", "納期", b, "", "ダミー教訓4", 3);
                Close("ダミー 同社・文なし", "価格", a, " ", "", 4);
                db.CloseSalesProject(current.Id, current.Revision, ProjectOutcomes.Other, "自分の理由", "自分の教訓", Now);

                var lessons = ProjectLessons.Related(current.Id, a, "価格", db.ListSalesProjects(), db.ListAllProjectEvents());
                Assert.Equal(new[] { "ダミー 同社・同種類", "ダミー 同社・別種類", "ダミー 別社・同種類" }, lessons.Select(l => l.Path).ToArray());
                Assert.Equal(new[] { ProjectLessons.SameBoth, ProjectLessons.SameCustomer, ProjectLessons.SameKind }, lessons.Select(l => l.Match).ToArray());
                Assert.Equal("ダミー教訓3", lessons[0].Lesson);
                Assert.Equal("ダミー理由2", lessons[2].Reason);
                Assert.Equal(ProjectOutcomes.NotAchieved, lessons[0].Outcome);
                Assert.Equal("ダミーA社", lessons[0].CustomerLabel);
            }
        }

        [Fact]
        public void For_consultation_only_the_same_customer_newest_first_up_to_ten()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var a = db.AddClient("ダミーA社　試作").CustomerId;
                var b = db.AddClient("ダミーB社　量産").CustomerId;
                var current = db.AddSalesProject("ダミー 現在", "価格", "", a, null, null, Now);
                for (var i = 0; i < 12; i++)
                {
                    var p = db.AddSalesProject("ダミー A社" + i, i % 2 == 0 ? "価格" : "納期", "", a, null, null, Now);
                    db.CloseSalesProject(p.Id, p.Revision, ProjectOutcomes.NotAchieved, "", "ダミーA教訓" + i, Now.AddDays(i));
                }
                var other = db.AddSalesProject("ダミー B社・同種類", "価格", "", b, null, null, Now);
                db.CloseSalesProject(other.Id, other.Revision, ProjectOutcomes.NotAchieved, "", "ダミーB教訓", Now.AddDays(30));
                db.CloseSalesProject(current.Id, current.Revision, ProjectOutcomes.Other, "", "自分の教訓", Now.AddDays(40));
                current = db.GetSalesProject(current.Id)!;

                var lessons = ProjectLessons.ForConsultation(current, db.ListSalesProjects(), db.ListAllProjectEvents());
                Assert.Equal(ProjectLessons.ConsultationMax, lessons.Count);
                Assert.Equal("ダミーA教訓11", lessons[0].Lesson); // 新しい順。種類の一致では並べ替えない
                Assert.DoesNotContain(lessons, l => l.Lesson == "ダミーB教訓" || l.Lesson == "自分の教訓");
                Assert.All(lessons, l => Assert.Equal(a, l.CustomerId));

                var noCustomer = db.AddSalesProject("ダミー 得意先なし", "価格", "", Now);
                Assert.Empty(ProjectLessons.ForConsultation(noCustomer, db.ListSalesProjects(), db.ListAllProjectEvents()));
            }
        }

        [Fact]
        public void Without_customer_or_kind_nothing_matches_and_each_close_after_reopen_is_kept()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var p = db.AddSalesProject("ダミー 繰り返し", "価格", "", Now);
                db.CloseSalesProject(p.Id, p.Revision, ProjectOutcomes.NotAchieved, "", "ダミー初回の教訓", Now);
                p = db.GetSalesProject(p.Id)!;
                db.ReopenSalesProject(p.Id, p.Revision, "ダミー再開", Now.AddDays(1));
                p = db.GetSalesProject(p.Id)!;
                db.CloseSalesProject(p.Id, p.Revision, ProjectOutcomes.Achieved, "", "ダミー2回目の教訓", Now.AddDays(2));

                Assert.Empty(ProjectLessons.Related(null, null, " ", db.ListSalesProjects(), db.ListAllProjectEvents()));
                var lessons = ProjectLessons.Related(null, null, "価格", db.ListSalesProjects(), db.ListAllProjectEvents());
                Assert.Equal(new[] { "ダミー2回目の教訓", "ダミー初回の教訓" }, lessons.Select(l => l.Lesson).ToArray()); // 再開の記録は出さない
                Assert.Equal("得意先未設定", lessons[0].CustomerLabel);
                Assert.Single(ProjectLessons.Related(null, null, "価格", db.ListSalesProjects(), db.ListAllProjectEvents(), 1));
            }
        }
    }
}
