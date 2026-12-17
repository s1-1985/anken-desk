using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    public sealed class ProjectPartImportTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.FromHours(9));

        [Fact]
        public void Preview_preserves_order_and_leading_zeroes_and_skips_both_kinds_of_registered_parts()
        {
            using (var directory = new TempDir())
            using (var db = new AnkenDb(Path.Combine(directory.Path, "anken.db")))
            {
                var project = db.AddSalesProject("ダミー案件A", "見積", "", Now);
                var other = db.AddSalesProject("ダミー案件B", "見積", "", Now);
                db.AddProjectPart(project.Id, "DUMMY-ONLY", "元の品名", Now);
                db.AddProjectPart(other.Id, "0012", "別案件の品名", Now);
                var client = db.AddClient("ダミー得意先");
                db.InsertAnken(new AnkenInput { ClientId = client.Id, PartNumber = "DUMMY-QUOTE",
                    RequestDate = Now.Date, ReplyDueDate = Now.Date.AddDays(1) }, "dummy-quote", project.Id);

                var plan = db.PrepareProjectPartImport(project,
                    "\r\n品番\t品名\r\n 0012 \tカバー\r\n\r\ndummy-only\t変更しない\r\nDUMMY-QUOTE\r\n0020\r\n");
                Assert.Equal(new[] { 3, 5, 6, 7 }, plan.Rows.Select(r => r.Line));
                Assert.Equal(new[] { "0012", "dummy-only", "DUMMY-QUOTE", "0020" }, plan.Rows.Select(r => r.PartNumber));
                Assert.Equal(new[] { false, true, true, false }, plan.Rows.Select(r => r.AlreadyRegistered));
                Assert.Single(db.ListProjectParts(project.Id));

                Assert.Equal(2, db.ApplyProjectPartImport(plan, Now));
                var parts = db.ListProjectParts(project.Id).ToDictionary(p => p.PartNumber);
                Assert.Equal("カバー", parts["0012"].PartName);
                Assert.Equal("", parts["0020"].PartName);
                Assert.Equal("元の品名", parts["DUMMY-ONLY"].PartName);
                Assert.False(parts.ContainsKey("DUMMY-QUOTE"));
                Assert.Equal("別案件の品名", Assert.Single(db.ListProjectParts(other.Id)).PartName);
                Assert.Throws<InvalidOperationException>(() => db.ApplyProjectPartImport(plan, Now));
            }
        }

        [Theory]
        [InlineData("品番\t品名\nDUMMY-1\nDUMMY-2\t品名\t余分", "3行目")]
        [InlineData("DUMMY-1\ndummy-1\t別表記", "2行目")]
        [InlineData("\t品名のみ", "1行目")]
        [InlineData("品番\t品名\r\n", "貼り付け")]
        public void Invalid_or_duplicate_rows_are_rejected_with_their_line(string input, string error)
        {
            using (var directory = new TempDir())
            using (var db = new AnkenDb(Path.Combine(directory.Path, "anken.db")))
            {
                var project = db.AddSalesProject("ダミー案件", "見積", "", Now);
                Assert.Contains(error, Assert.Throws<ArgumentException>(() => db.PrepareProjectPartImport(project, input)).Message);
                Assert.Empty(db.ListProjectParts(project.Id));
            }
        }

        [Fact]
        public void Changes_to_the_target_or_registration_status_require_a_new_preview()
        {
            using (var directory = new TempDir())
            using (var db = new AnkenDb(Path.Combine(directory.Path, "anken.db")))
            {
                var project = db.AddSalesProject("ダミー案件", "見積", "", Now);
                var plan = db.PrepareProjectPartImport(project, "DUMMY-A\nDUMMY-B");
                db.AddProjectPart(project.Id, "DUMMY-B", "", Now);
                Assert.Throws<InvalidOperationException>(() => db.ApplyProjectPartImport(plan, Now));
                Assert.Equal("DUMMY-B", Assert.Single(db.ListProjectParts(project.Id)).PartNumber);

                var preview = db.PrepareProjectPartImport(project, "DUMMY-A");
                db.UpdateSalesProject(project.Id, project.Revision, "ダミー変更", project.Kind, "", false, Now);
                Assert.Throws<InvalidOperationException>(() => db.ApplyProjectPartImport(preview, Now));
                Assert.Throws<InvalidOperationException>(() => db.PrepareProjectPartImport(project, "DUMMY-A"));
                Assert.Single(db.ListProjectParts(project.Id));
            }
        }

        [Fact]
        public void Database_failure_halfway_through_rolls_back_the_entire_import()
        {
            using (var directory = new TempDir())
            {
                var path = Path.Combine(directory.Path, "anken.db");
                using (var db = new AnkenDb(path))
                {
                    var project = db.AddSalesProject("ダミー案件", "見積", "", Now);
                    using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()))
                    {
                        connection.Open();
                        using (var cmd = connection.CreateCommand())
                        {
                            cmd.CommandText = "CREATE TRIGGER dummy_fail BEFORE INSERT ON project_part "
                                + "WHEN NEW.part_number='DUMMY-B' BEGIN SELECT RAISE(ABORT, 'dummy failure'); END";
                            cmd.ExecuteNonQuery();
                        }
                    }
                    var plan = db.PrepareProjectPartImport(project, "DUMMY-A\nDUMMY-B");
                    Assert.Throws<SqliteException>(() => db.ApplyProjectPartImport(plan, Now));
                    Assert.Empty(db.ListProjectParts(project.Id));
                }
            }
        }
    }
}
