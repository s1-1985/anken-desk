using System;
using System.IO;
using System.Linq;
using AnkenDesk.Core;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>案件の目的・戦略・制約と、変えた理由の履歴（DECISIONS.md 21、schema 15）。ダミーデータのみ。</summary>
    public class ProjectPolicyTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.FromHours(9));

        [Fact]
        public void Policy_is_formed_step_by_step_and_every_change_is_kept_with_its_reason()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                // 案件名だけで始める
                var p = db.AddSalesProject("ダミー案件", "見積依頼", "", Now);
                Assert.Equal("", p.Strategy);
                Assert.Equal("", p.Constraints);
                Assert.Empty(db.ListPolicyChanges(p.Id));

                // 分かった順に書き足す（空から書き始める）
                db.UpdateSalesProject(p.Id, p.Revision, p.Name, p.Kind, "ダミー目的", " ダミー戦略A ", null, "", false, null, null, Now.AddDays(1));
                p = db.GetSalesProject(p.Id)!;
                Assert.Equal("ダミー目的", p.Purpose);
                Assert.Equal("ダミー戦略A", p.Strategy);
                Assert.Equal("", p.Constraints); // nullは今の値のまま

                // 戦略を書き換え、制約を書き足す。理由は変わった欄すべてに付く
                db.UpdateSalesProject(p.Id, p.Revision, p.Name, p.Kind, "ダミー目的", "ダミー戦略B", "ダミー制約", " ダミーの理由 ", false, null, null, Now.AddDays(2));
                p = db.GetSalesProject(p.Id)!;
                Assert.Equal("ダミー戦略B", p.Strategy);
                Assert.Equal("ダミー制約", p.Constraints);

                var changes = db.ListPolicyChanges(p.Id); // 新しい順
                Assert.Equal(new[] { ProjectPolicy.Constraints, ProjectPolicy.Strategy, ProjectPolicy.Strategy, ProjectPolicy.Purpose },
                    changes.Select(c => c.Field).ToArray());
                Assert.Equal("ダミー戦略A", changes[1].OldText);
                Assert.Equal("ダミー戦略B", changes[1].NewText);
                Assert.Equal("ダミーの理由", changes[1].Reason);
                Assert.Equal("ダミーの理由", changes[0].Reason);
                Assert.Equal("", changes[0].OldText);
                Assert.Equal("", changes[2].OldText);
                Assert.Equal("", changes[2].Reason);
                Assert.Equal(Now.AddDays(1), changes[3].At);
                Assert.Equal("戦略・方針", changes[1].FieldLabel);

                // 何も変えずに保存しても、履歴は増えない
                db.UpdateSalesProject(p.Id, p.Revision, "ダミー改名", p.Kind, p.Purpose, p.Strategy, p.Constraints, "無関係", false, null, null, Now.AddDays(3));
                Assert.Equal(4, db.ListPolicyChanges(p.Id).Count);
            }
        }

        [Fact]
        public void Older_save_paths_keep_strategy_and_constraints_and_record_purpose_changes()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var p = db.AddSalesProject("ダミー", "", "目的1", "戦略1", "制約1", null, null, null, Now);
                Assert.Equal(3, db.ListPolicyChanges(p.Id).Count); // 登録時に書いたものも形成の1件目として残す
                var child = db.AddSalesProject("ダミー子", "", "", "子の戦略", "", null, p.Id, null, Now);
                Assert.Equal("子の戦略", child.Strategy);
                Assert.Single(db.ListPolicyChanges(child.Id));

                db.UpdateSalesProject(p.Id, p.Revision, p.Name, p.Kind, "目的2", false, null, null, Now.AddDays(1));
                p = db.GetSalesProject(p.Id)!;
                Assert.Equal("戦略1", p.Strategy);
                Assert.Equal("制約1", p.Constraints);

                db.UpdateSalesProject(p.Id, p.Revision, p.Name, p.Kind, "目的3", false, Now.AddDays(2));
                p = db.GetSalesProject(p.Id)!;
                Assert.Equal("戦略1", p.Strategy);

                var changes = db.ListPolicyChanges(p.Id);
                Assert.Equal(5, changes.Count);
                Assert.Equal(new[] { "目的2", "目的1" }, new[] { changes[0].OldText, changes[1].OldText });
                Assert.All(changes.Take(2), c => Assert.Equal(ProjectPolicy.Purpose, c.Field));
            }
        }

        [Fact]
        public void Rejected_saves_change_nothing_and_record_nothing()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var p = db.AddSalesProject("ダミー", "", "", "戦略1", "", null, null, null, Now);
                Assert.Throws<InvalidOperationException>(() =>
                    db.UpdateSalesProject(p.Id, p.Revision + 3, p.Name, p.Kind, "", "戦略2", "", "理由", false, null, null, Now));
                Assert.Throws<ArgumentException>(() =>
                    db.UpdateSalesProject(p.Id, p.Revision, p.Name, p.Kind, "", new string('x', 8001), "", "", false, null, null, Now));
                Assert.Throws<ArgumentException>(() =>
                    db.UpdateSalesProject(p.Id, p.Revision, p.Name, p.Kind, "", "戦略2", "", new string('x', 8001), false, null, null, Now));
                Assert.Throws<ArgumentException>(() => db.AddSalesProject("ダミー2", "", "", "", new string('x', 8001), null, null, null, Now));
                Assert.Equal("戦略1", db.GetSalesProject(p.Id)!.Strategy);
                Assert.Single(db.ListPolicyChanges(p.Id));
                Assert.Single(db.ListSalesProjects());
            }
        }

        [Theory]
        [InlineData("", "新しい戦略", "", "", false)]    // 空から書き始める：尋ねない
        [InlineData("戦略", "戦略", "", "", false)]      // 変えていない
        [InlineData(" 戦略 ", "戦略", "", "", false)]    // 前後の空白だけ
        [InlineData("戦略", "別の戦略", "", "", true)]   // 書き換え
        [InlineData("戦略", "", "", "", true)]           // 消した
        [InlineData("", "", "制約", "別の制約", true)]
        [InlineData("", "", "", "新しい制約", false)]
        public void Reason_is_asked_only_when_strategy_or_constraints_are_rewritten(string oldS, string newS, string oldC, string newC, bool expected)
            => Assert.Equal(expected, ProjectPolicy.NeedsReason(oldS, newS, oldC, newC));

        [Fact]
        public void A_schema_14_database_and_backup_upgrade_to_15_with_empty_strategy_and_no_history()
        {
            using (var t = new TempDir())
            {
                var workspace = Directory.CreateDirectory(Path.Combine(t.Path, "work")).FullName;
                var dbPath = Path.Combine(t.Path, "app", "anken.db");
                var backups = Directory.CreateDirectory(Path.Combine(t.Path, "backups")).FullName;
                var restores = Directory.CreateDirectory(Path.Combine(t.Path, "restores")).FullName;
                Guid id;
                using (var db = new AnkenDb(dbPath))
                {
                    db.SetSetting("workspace_root", workspace);
                    id = db.AddSalesProject("ダミー既存", "見積依頼", "既存の目的", Now).Id;
                }

                // schema 14の形に戻す（15で足した列・表を外す）
                Execute(dbPath, "DROP TABLE sales_project_policy_change; ALTER TABLE sales_project DROP COLUMN strategy; "
                    + "ALTER TABLE sales_project DROP COLUMN constraint_text; PRAGMA user_version=14;");
                var package = WorkspaceBackup.Create(dbPath, workspace, Path.Combine(t.Path, "app", "mail-staging"), backups, Now);
                Assert.Equal(14, WorkspaceBackup.Verify(package).Schema);

                using (var db = new AnkenDb(dbPath))
                {
                    var p = db.GetSalesProject(id)!;
                    Assert.Equal("既存の目的", p.Purpose);
                    Assert.Equal("", p.Strategy);
                    Assert.Equal("", p.Constraints);
                    Assert.Empty(db.ListPolicyChanges(id)); // 移行前の内容から履歴は作らない
                    db.UpdateSalesProject(p.Id, p.Revision, p.Name, p.Kind, p.Purpose, "ダミー戦略", "", "", false, null, null, Now);
                    Assert.Single(db.ListPolicyChanges(id));
                }
                Assert.Equal(15L, Scalar(dbPath, "PRAGMA user_version"));

                var result = WorkspaceBackup.Restore(package, restores, "restored");
                var restoredDb = Path.Combine(result.DataDirectory, "anken.db");
                using (var db = new AnkenDb(restoredDb))
                {
                    Assert.Equal("", db.GetSalesProject(id)!.Strategy);
                    Assert.Empty(db.ListPolicyChanges(id));
                }
                Assert.Equal(15L, Scalar(restoredDb, "PRAGMA user_version"));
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
