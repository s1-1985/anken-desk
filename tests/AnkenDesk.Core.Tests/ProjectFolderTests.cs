using System;
using System.IO;
using System.Linq;
using AnkenDesk.Core;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>営業案件のフォルダと、種類ごとのフォルダの雛形（DECISIONS.md 05、schema 16）。ダミーデータのみ。</summary>
    public class ProjectFolderTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.FromHours(9));

        [Fact]
        public void Template_text_is_one_folder_per_line_and_bad_names_are_rejected()
        {
            Assert.Equal(new[] { "1.客先とのやり取り", "2.資料" }, ProjectFolders.ParseTemplate(" 1.客先とのやり取り \r\n\r\n2.資料\n"));
            Assert.Empty(ProjectFolders.ParseTemplate(""));
            Assert.Throws<ArgumentException>(() => ProjectFolders.ParseTemplate("a\nb:c"));
            Assert.Throws<ArgumentException>(() => ProjectFolders.ParseTemplate("資料\n..\\外"));
            Assert.Throws<ArgumentException>(() => ProjectFolders.ParseTemplate(".."));
            Assert.Throws<ArgumentException>(() => ProjectFolders.ParseTemplate("CON"));
            Assert.Throws<ArgumentException>(() => ProjectFolders.ParseTemplate("Docs\ndocs")); // Windowsでは同じフォルダ
            Assert.Throws<ArgumentException>(() => ProjectFolders.ParseTemplate(new string('x', 101)));
            Assert.Throws<ArgumentException>(() => ProjectFolders.ParseTemplate(string.Join("\n", Enumerable.Range(1, 31).Select(i => "f" + i))));
        }

        [Fact]
        public void Templates_are_kept_per_kind_and_follow_a_renamed_kind()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                Assert.Empty(db.GetProjectKindFolderTemplate("価格")); // 最初は空（雛形は自分で登録する）
                db.SetProjectKindFolderTemplate("価格", "1.客先とのやり取り\n2.価格表");
                Assert.Equal(new[] { "1.客先とのやり取り", "2.価格表" }, db.GetProjectKindFolderTemplate("価格"));
                Assert.Empty(db.GetProjectKindFolderTemplate("納期"));
                db.RenameProjectKind("価格", "価格改定");
                Assert.Equal(2, db.GetProjectKindFolderTemplate("価格改定").Count);
                Assert.Empty(db.GetProjectKindFolderTemplate("登録の無い種類"));
                Assert.Throws<InvalidOperationException>(() => db.SetProjectKindFolderTemplate("登録の無い種類", "a"));
                Assert.Throws<ArgumentException>(() => db.SetProjectKindFolderTemplate("納期", "a|b"));
                Assert.Empty(db.GetProjectKindFolderTemplate("納期"));
            }
        }

        [Fact]
        public void Folders_are_made_only_on_request_under_the_customer_and_children_go_inside_the_parent()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var root = Directory.CreateDirectory(Path.Combine(t.Path, "work")).FullName;
                var customer = db.AddClient("ダミーA社　試作").CustomerId!.Value;
                db.SetProjectKindFolderTemplate("見積依頼", "1.依頼\n2.回答");
                db.SetProjectKindFolderTemplate("価格", "1.価格表");
                var noCustomer = db.AddSalesProject("ダミー得意先なし", "見積依頼", "", Now);
                Assert.Throws<InvalidOperationException>(() => db.PlanProjectFolder(noCustomer.Id, root));

                var top = db.AddSalesProject("ダミー/ステー量産", "見積依頼", "", customer, null, null, Now);
                Assert.Equal("", top.FolderPath);
                Assert.False(Directory.Exists(Path.Combine(root, ProjectFolders.Root))); // 登録しただけでは作らない

                var plan = db.PlanProjectFolder(top.Id, root);
                var expected = Path.Combine(ProjectFolders.Root, "ダミーA社", "20261214　ダミー_ステー量産");
                Assert.Equal(expected, plan.RelativePath);
                Assert.False(plan.AlreadyExists);
                Assert.Equal(new[] { "1.依頼", "2.回答" }, plan.Subfolders);
                Assert.False(Directory.Exists(plan.FullPath)); // 確認の段階ではまだ作らない

                db.CreateProjectFolder(plan, root);
                Assert.True(Directory.Exists(Path.Combine(root, expected, "1.依頼")));
                Assert.True(Directory.Exists(Path.Combine(root, expected, "2.回答")));
                top = db.GetSalesProject(top.Id)!;
                Assert.Equal(expected, top.FolderPath);
                Assert.Throws<InvalidOperationException>(() => db.PlanProjectFolder(top.Id, root)); // 作成済み
                Assert.Throws<InvalidOperationException>(() => db.CreateProjectFolder(plan, root));

                // 中の案件は、親のフォルダの中に作る。親のフォルダが無ければ作れない
                var child = db.AddSalesProject("ダミー価格改定", "価格", "", null, top.Id, null, Now.AddDays(1));
                var childPlan = db.PlanProjectFolder(child.Id, root);
                Assert.Equal(Path.Combine(expected, "20261215　ダミー価格改定"), childPlan.RelativePath);
                Assert.Equal(new[] { "1.価格表" }, childPlan.Subfolders);
                db.CreateProjectFolder(childPlan, root);
                Assert.True(Directory.Exists(Path.Combine(root, childPlan.RelativePath, "1.価格表")));

                var other = db.AddSalesProject("ダミー別", "見積依頼", "", customer, null, null, Now);
                var grandChild = db.AddSalesProject("ダミー孫", "価格", "", null, other.Id, null, Now);
                Assert.Throws<InvalidOperationException>(() => db.PlanProjectFolder(grandChild.Id, root));
            }
        }

        [Fact]
        public void An_existing_folder_is_reused_without_touching_its_files_but_not_one_used_by_another_project()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var root = Directory.CreateDirectory(Path.Combine(t.Path, "work")).FullName;
                var customer = db.AddClient("ダミーB社　量産").CustomerId!.Value;
                db.SetProjectKindFolderTemplate("見積依頼", "1.依頼\n2.回答");
                var p = db.AddSalesProject("ダミー案件", "見積依頼", "", customer, null, null, Now);
                var existing = Path.Combine(root, ProjectFolders.Root, "ダミーB社", "20261214　ダミー案件");
                Directory.CreateDirectory(Path.Combine(existing, "1.依頼"));
                File.WriteAllText(Path.Combine(existing, "1.依頼", "メモ.txt"), "ダミー");

                var plan = db.PlanProjectFolder(p.Id, root);
                Assert.True(plan.AlreadyExists);
                Assert.Equal(new[] { "2.回答" }, plan.Subfolders); // 既にあるものは作らない
                db.CreateProjectFolder(plan, root);
                Assert.Equal("ダミー", File.ReadAllText(Path.Combine(existing, "1.依頼", "メモ.txt")));
                Assert.True(Directory.Exists(Path.Combine(existing, "2.回答")));

                // 同じ名前・同じ日の案件は、同じ場所になるので作れない
                var twin = db.AddSalesProject("ダミー案件", "見積依頼", "", customer, null, null, Now);
                Assert.Throws<InvalidOperationException>(() => db.PlanProjectFolder(twin.Id, root));
            }
        }

        [Fact]
        public void A_plan_made_before_the_project_changed_creates_nothing()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var root = Directory.CreateDirectory(Path.Combine(t.Path, "work")).FullName;
                var customer = db.AddClient("ダミーC社").CustomerId!.Value;
                var p = db.AddSalesProject("ダミー旧名", "見積依頼", "", customer, null, null, Now);
                var plan = db.PlanProjectFolder(p.Id, root);
                db.UpdateSalesProject(p.Id, p.Revision, "ダミー新名", p.Kind, "", false, customer, null, Now);
                Assert.Throws<InvalidOperationException>(() => db.CreateProjectFolder(plan, root));
                Assert.False(Directory.Exists(Path.Combine(root, ProjectFolders.Root)));
                Assert.Equal("", db.GetSalesProject(p.Id)!.FolderPath);
            }
        }

        [Fact]
        public void A_folder_can_be_added_inside_the_project_folder_only()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var root = Directory.CreateDirectory(Path.Combine(t.Path, "work")).FullName;
                var customer = db.AddClient("ダミーD社").CustomerId!.Value;
                var p = db.AddSalesProject("ダミー案件", "納期", "", customer, null, null, Now);
                Assert.Throws<InvalidOperationException>(() => db.AddProjectSubfolder(p.Id, root, "追加")); // フォルダが無い
                db.CreateProjectFolder(db.PlanProjectFolder(p.Id, root), root); // 雛形が空でも案件のフォルダは作る
                p = db.GetSalesProject(p.Id)!;
                Assert.True(Directory.Exists(Path.Combine(root, p.FolderPath)));

                var made = db.AddProjectSubfolder(p.Id, root, " 3.客先打合せ ");
                Assert.Equal(Path.Combine(root, p.FolderPath, "3.客先打合せ"), made);
                Assert.True(Directory.Exists(made));
                Assert.Throws<InvalidOperationException>(() => db.AddProjectSubfolder(p.Id, root, "3.客先打合せ"));
                Assert.Throws<ArgumentException>(() => db.AddProjectSubfolder(p.Id, root, ".."));
                Assert.Throws<ArgumentException>(() => db.AddProjectSubfolder(p.Id, root, "a/b"));
                Assert.Throws<ArgumentException>(() => db.AddProjectSubfolder(p.Id, root, ""));
            }
        }

        [Fact]
        public void Paths_outside_the_workspace_are_refused()
        {
            using (var t = new TempDir())
            {
                var root = Directory.CreateDirectory(Path.Combine(t.Path, "work")).FullName;
                Assert.Throws<InvalidOperationException>(() => ProjectFolders.FullPath(root, Path.Combine("..", "外")));
                Assert.Throws<InvalidOperationException>(() => ProjectFolders.FullPath(root, "."));
                Assert.Throws<InvalidOperationException>(() => ProjectFolders.FullPath(root, root));
                Assert.Throws<InvalidOperationException>(() => ProjectFolders.FullPath("", "a"));
                Assert.Equal(Path.Combine(root, "a", "b"), ProjectFolders.FullPath(root, Path.Combine("a", "b")));
                Assert.Throws<InvalidOperationException>(() => ProjectFolders.CheckNoLinks(root, root));
                Assert.Throws<InvalidOperationException>(() => ProjectFolders.CheckNoLinks(root, root + "-別"));
            }
        }

        [Fact]
        public void A_workspace_at_the_top_of_a_drive_resolves_folders_from_the_absolute_root()
        {
            using (var t = new TempDir())
            {
                var root = Path.GetPathRoot(t.Path)!;
                var relative = Path.Combine(t.Path.Substring(root.Length), "案件フォルダ");
                var expected = Path.Combine(t.Path, "案件フォルダ");

                var full = ProjectFolders.FullPath(root, relative);
                Assert.Equal(expected, full);
                ProjectFolders.CheckNoLinks(root, full + Path.DirectorySeparatorChar);
                Assert.False(Directory.Exists(full));
                Assert.Throws<InvalidOperationException>(() => ProjectFolders.FullPath(root, "."));
                Assert.Throws<InvalidOperationException>(() => ProjectFolders.CheckNoLinks(root, root));
            }
        }

        [Fact]
        public void A_schema_15_database_and_backup_upgrade_without_making_folders()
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
                    id = db.AddSalesProject("ダミー既存", "見積依頼", "", Now).Id;
                }

                // schema 15の形に戻す（16で足した列を外す）
                Execute(dbPath, "ALTER TABLE sales_project DROP COLUMN folder_path; ALTER TABLE project_kind DROP COLUMN folder_template; PRAGMA user_version=15;");
                var package = WorkspaceBackup.Create(dbPath, workspace, Path.Combine(t.Path, "app", "mail-staging"), backups, Now);
                Assert.Equal(15, WorkspaceBackup.Verify(package).Schema);

                using (var db = new AnkenDb(dbPath))
                {
                    Assert.Equal("", db.GetSalesProject(id)!.FolderPath);
                    Assert.Empty(db.GetProjectKindFolderTemplate("見積依頼"));
                }
                Assert.Equal(19L, Scalar(dbPath, "PRAGMA user_version"));
                Assert.Empty(Directory.GetDirectories(workspace)); // 移行ではフォルダを作らない

                var result = WorkspaceBackup.Restore(package, restores, "restored");
                var restoredDb = Path.Combine(result.DataDirectory, "anken.db");
                using (var db = new AnkenDb(restoredDb)) Assert.Equal("", db.GetSalesProject(id)!.FolderPath);
                Assert.Equal(19L, Scalar(restoredDb, "PRAGMA user_version"));
            }
        }

        [Fact]
        public void Folders_are_not_made_through_a_link_that_leads_outside_the_workspace()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var root = Directory.CreateDirectory(Path.Combine(t.Path, "work")).FullName;
                var outside = Directory.CreateDirectory(Path.Combine(t.Path, "outside")).FullName;
                var customer = db.AddClient("ダミーA社　試作").CustomerId!.Value;
                var project = db.AddSalesProject("ダミー案件", "見積依頼", "", customer, null, null, Now);

                // 「_営業案件」が外を指すリンク：確認の段階で拒否し、外には何も作らない
                Directory.CreateSymbolicLink(Path.Combine(root, ProjectFolders.Root), outside);
                Assert.Throws<InvalidOperationException>(() => db.PlanProjectFolder(project.Id, root));
                Assert.Empty(Directory.GetFileSystemEntries(outside));

                // 確認のあとでリンクに差し替えられた場合も、作る段階で拒否する
                Directory.Delete(Path.Combine(root, ProjectFolders.Root));
                var plan = db.PlanProjectFolder(project.Id, root);
                Directory.CreateSymbolicLink(Path.Combine(root, ProjectFolders.Root), outside);
                Assert.Throws<InvalidOperationException>(() => db.CreateProjectFolder(plan, root));
                Assert.Empty(Directory.GetFileSystemEntries(outside));
                Assert.Equal("", db.GetSalesProject(project.Id)!.FolderPath);

                // 作ったあとで案件のフォルダが外へのリンクに替わったら、フォルダを足せない
                Directory.Delete(Path.Combine(root, ProjectFolders.Root));
                db.CreateProjectFolder(db.PlanProjectFolder(project.Id, root), root);
                var folder = Path.Combine(root, db.GetSalesProject(project.Id)!.FolderPath);
                Directory.Delete(folder);
                Directory.CreateSymbolicLink(folder, outside);
                Assert.Throws<InvalidOperationException>(() => db.AddProjectSubfolder(project.Id, root, "4.打合せ"));
                Assert.Empty(Directory.GetFileSystemEntries(outside));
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
