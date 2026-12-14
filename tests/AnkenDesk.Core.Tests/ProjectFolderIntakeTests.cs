using System;
using System.IO;
using System.Linq;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>営業案件のフォルダに置いたファイルを、資料の保管庫へ取り込む（ダミーデータのみ）。</summary>
    public sealed class ProjectFolderIntakeTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.FromHours(9));

        private sealed class Fixture : IDisposable
        {
            public TempDir Temp { get; } = new TempDir();
            public AnkenDb Db { get; }
            public string Workspace { get; }
            public LocalDocumentStore Store { get; }
            public SalesProject Project { get; private set; }
            public SalesProject Child { get; private set; }
            public string Folder => Path.Combine(Workspace, Project.FolderPath);
            public string ChildFolder => Path.Combine(Workspace, Child.FolderPath);

            public Fixture()
            {
                Db = new AnkenDb(Path.Combine(Temp.Path, "a.db"));
                Workspace = Directory.CreateDirectory(Path.Combine(Temp.Path, "work")).FullName;
                Store = new LocalDocumentStore(Path.Combine(Workspace, "_案件デスク資料"));
                var customer = Db.AddClient("ダミーA社").CustomerId!.Value;
                Db.SetProjectKindFolderTemplate("見積依頼", "1.見積\n2.客先とのやり取り");
                var project = Db.AddSalesProject("ダミー案件", "見積依頼", "", customer, null, null, Now);
                Db.CreateProjectFolder(Db.PlanProjectFolder(project.Id, Workspace), Workspace);
                var child = Db.AddSalesProject("ダミー中の案件", "見積依頼", "", null, project.Id, null, Now);
                Db.CreateProjectFolder(Db.PlanProjectFolder(child.Id, Workspace), Workspace);
                Project = Db.GetSalesProject(project.Id)!;
                Child = Db.GetSalesProject(child.Id)!;
            }

            public string Put(string relative, string text)
            {
                var path = Path.Combine(Folder, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, text);
                return path;
            }

            public FolderIntakePlan Plan() => ProjectFolderIntake.Plan(Store, Project, Workspace, new[] { ChildFolder });

            public FolderIntakeItem Item(FolderIntakePlan plan, string relative) => plan.Items.Single(i => i.RelativePath == relative);

            public void Dispose() { Db.Dispose(); Temp.Dispose(); }
        }

        private static string P(params string[] parts) => Path.Combine(parts);

        [Fact]
        public void Files_placed_in_the_project_folder_are_imported_once_and_linked_to_the_project()
        {
            using (var f = new Fixture())
            {
                var quote = f.Put(P("1.見積", "ダミー見積.pdf"), "ダミー見積");
                f.Put(P("2.客先とのやり取り", "ダミー連絡.txt"), "ダミー連絡");
                f.Put("ダミー直下.txt", "ダミー直下");
                f.Put(P("1.見積", "~$ダミー見積.xlsx"), "一時");
                f.Put("Thumbs.db", "管理");
                f.Put(".ダミー隠し.txt", "隠し");
                File.WriteAllText(Path.Combine(f.ChildFolder, "ダミー中の案件の資料.txt"), "中の案件");
                var written = File.GetLastWriteTimeUtc(quote);

                var plan = f.Plan();
                Assert.Equal(3, plan.ImportCount);
                Assert.Equal("見積", f.Item(plan, P("1.見積", "ダミー見積.pdf")).Category); // 番号を除いたフォルダ名が分類名なら、その分類
                Assert.Equal("その他", f.Item(plan, P("2.客先とのやり取り", "ダミー連絡.txt")).Category);
                Assert.Equal("その他", f.Item(plan, "ダミー直下.txt").Category);
                Assert.DoesNotContain(plan.Items, i => i.RelativePath.Contains("中の案件")); // 中の案件のフォルダは親で取り込まない
                Assert.Contains(plan.Excluded, e => e.Contains("別の案件のフォルダ"));
                Assert.Contains(plan.Excluded, e => e.Contains("Officeの一時ファイル"));
                Assert.Contains(plan.Excluded, e => e.Contains("Windowsの管理用ファイル"));
                Assert.Contains(plan.Excluded, e => e.Contains("隠しファイル"));
                Assert.Empty(f.Store.ListReceipts()); // 計画の時点では何も書かない

                var result = ProjectFolderIntake.Import(f.Store, f.Project, plan, Now);
                Assert.Empty(result.Errors);
                Assert.Equal(3, result.Imported);
                var linked = f.Store.ListAssignments().Where(a => a.ProjectId == f.Project.Id.ToString("N")).ToList();
                Assert.Equal(3, linked.Count);
                Assert.Contains(linked, a => a.Category == "見積");
                Assert.All(linked, a => Assert.StartsWith(ProjectFolderIntake.ReasonPrefix, a.Reason));
                Assert.Equal("ダミー見積", File.ReadAllText(quote)); // 元のファイルは読むだけ
                Assert.Equal(written, File.GetLastWriteTimeUtc(quote));

                var again = f.Plan();
                Assert.Equal(0, again.ImportCount); // 2回目は何も取り込まない
                Assert.All(again.Items, i => Assert.Equal(FolderIntakeItem.Done, i.Status));
                Assert.Equal(0, ProjectFolderIntake.Import(f.Store, f.Project, again, Now).Imported);
                Assert.Equal(3, f.Store.ListReceipts().Count);
            }
        }

        [Fact]
        public void Changed_files_are_imported_again_but_removed_links_and_duplicates_are_left_alone()
        {
            using (var f = new Fixture())
            {
                var changed = f.Put("ダミー変更.txt", "版1");
                var removed = f.Put("ダミー外す.txt", "外す");
                ProjectFolderIntake.Import(f.Store, f.Project, f.Plan(), Now);

                File.WriteAllText(changed, "版2");
                var receipt = f.Store.ListReceipts().Single(r => r.SourcePath == Path.GetFullPath(removed));
                f.Store.Unassign(receipt.Id, f.Project, "ダミーの理由", Now);
                f.Put(P("写し", "ダミー変更の控え.txt"), "版1"); // 同じ内容を別の場所に置いた
                var manual = f.Put("ダミー手で取込.txt", "手で取込");
                f.Store.Receive(manual, Guid.NewGuid(), Now); // 資料画面から取り込み、関連付けていない

                var plan = f.Plan();
                Assert.Equal(FolderIntakeItem.Changed, f.Item(plan, "ダミー変更.txt").Status);
                Assert.Equal(FolderIntakeItem.Removed, f.Item(plan, "ダミー外す.txt").Status); // 本人が外した関連を戻さない
                Assert.Equal(FolderIntakeItem.SameContent, f.Item(plan, P("写し", "ダミー変更の控え.txt")).Status);
                Assert.Equal(FolderIntakeItem.NotLinked, f.Item(plan, "ダミー手で取込.txt").Status);
                Assert.Equal(2, plan.ImportCount);

                var before = f.Store.ListReceipts().Count;
                var result = ProjectFolderIntake.Import(f.Store, f.Project, plan, Now.AddMinutes(1));
                Assert.Empty(result.Errors);
                Assert.Equal(2, result.Imported);
                Assert.Equal(before + 1, f.Store.ListReceipts().Count); // 関連付けだけのものは原本を増やさない
                Assert.DoesNotContain(f.Store.ListAssignments(), a => a.ReceiptId == receipt.Id); // 外した関連はそのまま
                Assert.Equal(0, f.Plan().ImportCount);
            }
        }

        [Fact]
        public void Nothing_is_read_without_a_project_folder_or_when_the_folder_and_store_overlap()
        {
            using (var f = new Fixture())
            {
                var noFolder = f.Db.AddSalesProject("ダミーフォルダなし", "見積依頼", "", Now);
                Assert.Throws<InvalidOperationException>(() => ProjectFolderIntake.Plan(f.Store, noFolder, f.Workspace, new string[0]));

                Directory.Delete(f.Folder, true);
                Assert.Throws<DirectoryNotFoundException>(() => f.Plan());

                var inside = new LocalDocumentStore(Path.Combine(f.ChildFolder, "保管庫"));
                Assert.Throws<InvalidOperationException>(() => ProjectFolderIntake.Plan(inside, f.Child, f.Workspace, new string[0]));

                var plan = ProjectFolderIntake.Plan(f.Store, f.Child, f.Workspace, new string[0]);
                Assert.Throws<InvalidOperationException>(() => ProjectFolderIntake.Import(f.Store, f.Project, plan, Now)); // 確認した案件と違う
            }
        }

        [Fact]
        public void Category_comes_only_from_the_top_folder_name()
        {
            Assert.Equal("議事録", ProjectFolderIntake.CategoryFor(P("13.議事録", "ダミー.txt")));
            Assert.Equal("図面・仕様書", ProjectFolderIntake.CategoryFor(P("図面・仕様書", "下", "ダミー.txt")));
            Assert.Equal("その他", ProjectFolderIntake.CategoryFor(P("ダミー", "議事録", "ダミー.txt")));
            Assert.Equal("その他", ProjectFolderIntake.CategoryFor("議事録.txt"));
        }
    }
}
