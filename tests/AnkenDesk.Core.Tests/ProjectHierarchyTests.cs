using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>得意先（会社）→案件→子の案件・品番の階層（schema 12、PROJECT_HIERARCHY.md）。データはすべてダミー。</summary>
    public sealed class ProjectHierarchyTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.FromHours(9));

        // schema 12・13で足した表・列を外し、schema 11の形に戻す（外部キー付きの列はDROP COLUMNできないため、sales_projectは作り直す）。
        private const string BackToV11 = "PRAGMA foreign_keys=OFF; DROP TABLE IF EXISTS sales_project_event; DROP TABLE project_part; DROP TABLE project_kind; DROP INDEX idx_sales_project_parent; "
            + "CREATE TABLE sales_project_v11 (id TEXT PRIMARY KEY NOT NULL, name TEXT NOT NULL, kind TEXT NOT NULL, purpose TEXT NOT NULL, "
            + "is_closed INTEGER NOT NULL DEFAULT 0 CHECK (is_closed IN (0,1)), revision INTEGER NOT NULL DEFAULT 1, created_at TEXT NOT NULL, updated_at TEXT NOT NULL); "
            + "INSERT INTO sales_project_v11 SELECT id,name,kind,purpose,is_closed,revision,created_at,updated_at FROM sales_project; "
            + "DROP TABLE sales_project; ALTER TABLE sales_project_v11 RENAME TO sales_project; "
            + "DROP TABLE customer; ALTER TABLE client DROP COLUMN customer_id; PRAGMA user_version=11;";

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

        private static long Quote(AnkenDb db, long clientId, string part)
            => db.InsertAnken(new AnkenInput { ClientId = clientId, PartNumber = part, RequestDate = Now.Date, ReplyDueDate = Now.Date.AddDays(3) }, "dummy-" + part).Id;

        [Theory]
        [InlineData("ダミーA社　試作", "ダミーA社")]
        [InlineData("ダミーA社　量産　二次", "ダミーA社")]
        [InlineData("ダミーB社", "ダミーB社")]
        [InlineData("ダミーC社 試作", "ダミーC社 試作")] // 半角空白は区切りにしない（決まりは全角空白）
        [InlineData("　ダミーD社", "ダミーD社")]
        public void Customer_name_is_the_part_before_the_first_full_width_space(string client, string expected)
            => Assert.Equal(expected, AnkenDb.CustomerNameFor(client));

        [Fact]
        public void V11_upgrade_creates_customers_assigns_projects_only_when_unambiguous_and_registers_kinds()
        {
            using (var t = new TempDir())
            {
                var path = Path.Combine(t.Path, "a.db");
                Guid single, mixed, empty;
                long trial, mass, other;
                using (var db = new AnkenDb(path))
                {
                    trial = db.AddClient("ダミーA社　試作").Id; mass = db.AddClient("ダミーA社　量産").Id; other = db.AddClient("ダミーB社").Id;
                    single = db.AddSalesProject("ダミー案件1", "見積", "", Now).Id;
                    mixed = db.AddSalesProject("ダミー案件2", "独自の種類", "", Now).Id;
                    empty = db.AddSalesProject("ダミー案件3", "", "", Now).Id;
                    db.LinkQuoteToProject(single, Quote(db, trial, "D-1"), Now);
                    db.LinkQuoteToProject(single, Quote(db, mass, "D-2"), Now);
                    db.LinkQuoteToProject(mixed, Quote(db, trial, "D-3"), Now);
                    db.LinkQuoteToProject(mixed, Quote(db, other, "D-4"), Now);
                }
                Execute(path, BackToV11);
                Assert.Equal(11L, Scalar(path, "PRAGMA user_version"));

                using (var db = new AnkenDb(path))
                {
                    Assert.NotNull(db.LastMigrationBackupPath); // 移行前の控え
                    var customers = db.ListCustomers();
                    Assert.Equal(new[] { "ダミーA社", "ダミーB社" }, customers.Select(c => c.Name).ToArray());
                    var a = customers.Single(c => c.Name == "ダミーA社");
                    Assert.Equal(2, a.ClientCount);
                    Assert.Equal(a.Id, db.GetClient(trial)!.CustomerId);
                    Assert.Equal(a.Id, db.GetClient(mass)!.CustomerId);

                    // 見積の会社が1社なら得意先を付ける。2社以上・0社は空のまま。関連付けは外さない。
                    var projects = db.ListSalesProjects().ToDictionary(p => p.Id);
                    Assert.Equal(a.Id, projects[single].CustomerId);
                    Assert.Equal("ダミーA社", projects[single].CustomerName);
                    Assert.Null(projects[mixed].CustomerId);
                    Assert.Null(projects[empty].CustomerId);
                    Assert.Equal(2, projects[mixed].QuoteCount);
                    Assert.All(projects.Values, p => Assert.Null(p.ParentId));

                    // 種類：旧「見積」は「見積依頼」。初期の一覧のあとに、既存の案件の種類を足す。
                    Assert.Equal("見積依頼", projects[single].Kind);
                    Assert.Equal(AnkenDb.DefaultProjectKinds.Concat(new[] { "独自の種類" }).ToArray(), db.ListProjectKinds().ToArray());
                }
                Assert.Equal(19L, Scalar(path, "PRAGMA user_version"));
            }
        }

        [Fact]
        public void New_database_has_default_kinds_and_new_clients_join_their_company()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                Assert.Equal(AnkenDb.DefaultProjectKinds.ToArray(), db.ListProjectKinds().ToArray());
                var first = db.AddClient("ダミーA社　試作");
                var second = db.AddClient("ダミーA社　量産");
                Assert.NotNull(first.CustomerId);
                Assert.Equal(first.CustomerId, second.CustomerId);
                Assert.Single(db.ListCustomers());
                Assert.Throws<InvalidOperationException>(() => db.AddClient("ダミーA社　試作")); // 重複は従来どおり拒否し、会社も増やさない
                Assert.Single(db.ListCustomers());
            }
        }

        [Fact]
        public void Child_projects_inherit_the_parent_customer_and_reject_a_different_one()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var a = db.AddCustomer("ダミーA社"); var b = db.AddCustomer("ダミーB社");
                var parent = db.AddSalesProject("ダミー親", "見積依頼", "", a.Id, null, null, Now);
                var child = db.AddSalesProject("ダミー子", "価格", "", null, parent.Id, new DateTime(2026, 12, 20), Now);
                Assert.Equal(parent.Id, child.ParentId);
                Assert.Equal(a.Id, child.CustomerId);
                Assert.Equal(new DateTime(2026, 12, 20), child.DueDate);
                Assert.Equal(1, db.GetSalesProject(parent.Id)!.ChildCount);
                var grandchild = db.AddSalesProject("ダミー孫", "その他", "", a.Id, child.Id, null, Now);
                Assert.Equal(new[] { parent.Id, child.Id, grandchild.Id }.OrderBy(x => x), db.ListSalesProjectSubtree(parent.Id).OrderBy(x => x));
                Assert.Throws<InvalidOperationException>(() => db.AddSalesProject("ダミー別", "", "", b.Id, parent.Id, null, Now));
                Assert.Throws<InvalidOperationException>(() => db.AddSalesProject("ダミー迷子", "", "", null, Guid.NewGuid(), null, Now));
                Assert.Throws<InvalidOperationException>(() => db.AddSalesProject("ダミー無効", "", "", 9999, null, null, Now));
                Assert.Equal(3, db.ListSalesProjects().Count);
            }
        }

        [Fact]
        public void Customer_change_cascades_to_children_and_respects_linked_quotes_and_revisions()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var clientA = db.AddClient("ダミーA社　試作"); var clientB = db.AddClient("ダミーB社　量産");
                var a = clientA.CustomerId!.Value; var b = clientB.CustomerId!.Value;
                var parent = db.AddSalesProject("ダミー親", "見積依頼", "", Now);
                var child = db.AddSalesProject("ダミー子", "価格", "", null, parent.Id, null, Now);
                db.LinkQuoteToProject(child.Id, Quote(db, clientA.Id, "D-1"), Now);

                db.SetSalesProjectCustomer(parent.Id, parent.Revision, a, Now);
                Assert.Equal(a, db.GetSalesProject(child.Id)!.CustomerId);
                var current = db.GetSalesProject(parent.Id)!;
                Assert.Throws<InvalidOperationException>(() => db.SetSalesProjectCustomer(parent.Id, parent.Revision, a, Now)); // 古い版
                Assert.Throws<InvalidOperationException>(() => db.SetSalesProjectCustomer(current.Id, current.Revision, b, Now)); // 子の見積はA社
                Assert.Equal(a, db.GetSalesProject(child.Id)!.CustomerId);
                var childNow = db.GetSalesProject(child.Id)!;
                Assert.Throws<InvalidOperationException>(() => db.SetSalesProjectCustomer(child.Id, childNow.Revision, a, Now)); // 子は親に合わせる

                db.SetSalesProjectCustomer(current.Id, current.Revision, null, Now); // 未設定へ戻すのは可
                Assert.Null(db.GetSalesProject(child.Id)!.CustomerId);
            }
        }

        [Fact]
        public void Quotes_of_another_customer_are_not_linked_but_projects_without_customer_keep_old_behavior()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var clientA = db.AddClient("ダミーA社　試作"); var clientB = db.AddClient("ダミーB社");
                var project = db.AddSalesProject("ダミー案件", "見積依頼", "", clientA.CustomerId, null, null, Now);
                var quoteB = Quote(db, clientB.Id, "D-B");
                Assert.Throws<InvalidOperationException>(() => db.LinkQuoteToProject(project.Id, quoteB, Now));
                Assert.Empty(db.ListProjectQuotes(project.Id));
                db.LinkQuoteToProject(project.Id, Quote(db, clientA.Id, "D-A"), Now);
                Assert.Single(db.ListProjectQuotes(project.Id));

                var legacy = db.AddSalesProject("ダミー旧案件", "", "", Now); // 得意先未設定
                db.LinkQuoteToProject(legacy.Id, quoteB, Now);
                Assert.Single(db.ListProjectQuotes(legacy.Id));
            }
        }

        [Fact]
        public void Moving_projects_rejects_cycles_and_follows_the_new_parent_customer()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var clientA = db.AddClient("ダミーA社　試作"); var clientB = db.AddClient("ダミーB社");
                var a = clientA.CustomerId!.Value; var b = clientB.CustomerId!.Value;
                var root = db.AddSalesProject("ダミー親", "見積依頼", "", a, null, null, Now);
                var child = db.AddSalesProject("ダミー子", "価格", "", null, root.Id, null, Now);
                Assert.Throws<InvalidOperationException>(() => db.MoveSalesProject(root.Id, root.Revision, child.Id, Now));
                Assert.Throws<InvalidOperationException>(() => db.MoveSalesProject(root.Id, root.Revision, root.Id, Now));

                var loose = db.AddSalesProject("ダミー独立", "納期", "", Now); // 得意先未設定
                db.MoveSalesProject(loose.Id, loose.Revision, child.Id, Now);
                var moved = db.GetSalesProject(loose.Id)!;
                Assert.Equal(child.Id, moved.ParentId);
                Assert.Equal(a, moved.CustomerId);

                db.MoveSalesProject(moved.Id, moved.Revision, null, Now); // 得意先の直下へ。得意先は保つ
                moved = db.GetSalesProject(loose.Id)!;
                Assert.Null(moved.ParentId);
                Assert.Equal(a, moved.CustomerId);

                var other = db.AddSalesProject("ダミーB社の案件", "", "", b, null, null, Now);
                db.LinkQuoteToProject(moved.Id, Quote(db, clientA.Id, "D-1"), Now);
                Assert.Throws<InvalidOperationException>(() => db.MoveSalesProject(moved.Id, moved.Revision, other.Id, Now)); // A社の見積を持つ

                var noCustomer = db.AddSalesProject("ダミー未設定", "", "", Now);
                Assert.Throws<InvalidOperationException>(() => db.MoveSalesProject(moved.Id, moved.Revision, noCustomer.Id, Now));
                Assert.Null(db.GetSalesProject(loose.Id)!.ParentId);
            }
        }

        [Fact]
        public void Kinds_can_be_added_renamed_with_projects_reordered_and_deleted_only_when_unused()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                db.AddProjectKind("ダミー種類");
                Assert.Throws<InvalidOperationException>(() => db.AddProjectKind("ダミー種類"));
                Assert.Throws<ArgumentException>(() => db.AddProjectKind("　"));
                var project = db.AddSalesProject("ダミー案件", "ダミー種類", "", Now);
                db.RenameProjectKind("ダミー種類", "ダミー種類2");
                Assert.Equal("ダミー種類2", db.GetSalesProject(project.Id)!.Kind);
                Assert.Throws<InvalidOperationException>(() => db.RenameProjectKind("ダミー種類2", "価格"));
                Assert.Throws<InvalidOperationException>(() => db.DeleteProjectKind("ダミー種類2"));
                db.DeleteProjectKind("金型");
                Assert.DoesNotContain("金型", db.ListProjectKinds());

                var reversed = db.ListProjectKinds().Reverse().ToList();
                db.SetProjectKindOrder(reversed);
                Assert.Equal(reversed, db.ListProjectKinds());
                Assert.Throws<InvalidOperationException>(() => db.SetProjectKindOrder(reversed.Skip(1).ToList()));
                Assert.Throws<InvalidOperationException>(() => db.SetProjectKindOrder(reversed.Select(k => k == "価格" ? "存在しない" : k).ToList()));
                Assert.Equal(reversed, db.ListProjectKinds());
            }
        }

        [Fact]
        public void Parts_without_quotes_can_appear_in_several_projects_and_be_removed()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var first = db.AddSalesProject("ダミー見積依頼", "見積依頼", "", Now);
                var second = db.AddSalesProject("ダミー価格", "価格", "", null, first.Id, null, Now);
                var part = db.AddProjectPart(first.Id, " X-001 ", "ダミー品名", Now);
                db.AddProjectPart(second.Id, "X-001", "", Now);
                Assert.Equal("X-001", part.PartNumber);
                Assert.Single(db.ListProjectParts(first.Id));
                Assert.Equal(1, db.GetSalesProject(second.Id)!.PartCount);
                Assert.Throws<ArgumentException>(() => db.AddProjectPart(first.Id, " ", "", Now));
                Assert.Throws<InvalidOperationException>(() => db.AddProjectPart(Guid.NewGuid(), "X-002", "", Now));
                Assert.True(db.RemoveProjectPart(part.Id));
                Assert.False(db.RemoveProjectPart(part.Id));
                Assert.Empty(db.ListProjectParts(first.Id));
                Assert.Single(db.ListProjectParts(second.Id));
            }
        }

        [Fact]
        public void Due_date_can_be_set_and_cleared_with_revision_check()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var project = db.AddSalesProject("ダミー案件", "納期", "", Now);
                db.SetSalesProjectDueDate(project.Id, project.Revision, new DateTime(2026, 12, 24), Now);
                var updated = db.GetSalesProject(project.Id)!;
                Assert.Equal(new DateTime(2026, 12, 24), updated.DueDate);
                Assert.Throws<InvalidOperationException>(() => db.SetSalesProjectDueDate(project.Id, project.Revision, null, Now));
                db.SetSalesProjectDueDate(updated.Id, updated.Revision, null, Now);
                Assert.Null(db.GetSalesProject(project.Id)!.DueDate);
            }
        }

        [Fact]
        public void Clients_move_between_companies_only_when_linked_projects_agree_and_companies_delete_only_when_empty()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var client = db.AddClient("ダミー得意先　試作"); // 会社「ダミー得意先」が自動で作られる
                var real = db.AddCustomer("ダミー正しい会社");
                db.AssignClientToCustomer(client.Id, real.Id);
                Assert.Equal(real.Id, db.GetClient(client.Id)!.CustomerId);

                var project = db.AddSalesProject("ダミー案件", "見積依頼", "", real.Id, null, null, Now);
                db.LinkQuoteToProject(project.Id, Quote(db, client.Id, "D-1"), Now);
                var wrong = db.ListCustomers().Single(c => c.Name == "ダミー得意先");
                Assert.Throws<InvalidOperationException>(() => db.AssignClientToCustomer(client.Id, wrong.Id));
                Assert.Equal(real.Id, db.GetClient(client.Id)!.CustomerId);

                db.RenameCustomer(real.Id, "ダミー改名");
                Assert.Equal("ダミー改名", db.GetSalesProject(project.Id)!.CustomerName);
                Assert.Equal("ダミー得意先　試作", db.GetClient(client.Id)!.Name); // 得意先・種別の名前（フォルダ名）は変えない
                Assert.Throws<InvalidOperationException>(() => db.RenameCustomer(real.Id, "ダミー得意先"));
                Assert.Throws<InvalidOperationException>(() => db.DeleteCustomer(real.Id));
                db.DeleteCustomer(wrong.Id);
                Assert.Single(db.ListCustomers());
            }
        }

        [Fact]
        public void New_client_can_join_a_chosen_company_instead_of_the_name_rule()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var a = db.AddCustomer("ダミーA社");
                var client = db.AddClient("ダミーA社 試作", a.Id); // 半角空白でも、選んだ会社に入る
                Assert.Equal(a.Id, client.CustomerId);
                Assert.Equal(a.Id, db.ListClients().Single().CustomerId);
                Assert.Single(db.ListCustomers()); // 名前から会社を作らない
                Assert.Throws<InvalidOperationException>(() => db.AddClient("ダミーB社　量産", 9999));
                Assert.Single(db.ListClients()); // 無効な会社なら登録しない
            }
        }

        [Fact]
        public void Merging_companies_moves_clients_and_project_trees_and_deletes_the_source()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var right = db.AddClient("ダミーA社　試作");
                var split = db.AddClient("ダミーA社 量産"); // 半角空白のため、別の会社として作られた
                Assert.NotEqual(right.CustomerId, split.CustomerId);
                var into = right.CustomerId!.Value; var from = split.CustomerId!.Value;
                var other = db.AddClient("ダミーB社　試作").CustomerId!.Value;

                var parent = db.AddSalesProject("ダミー親", "見積依頼", "", from, null, null, Now);
                var child = db.AddSalesProject("ダミー子", "価格", "", null, parent.Id, null, Now);
                db.LinkQuoteToProject(child.Id, Quote(db, split.Id, "M-1"), Now);
                var untouched = db.AddSalesProject("ダミー別", "納期", "", other, null, null, Now);

                db.MergeCustomer(from, into, Now);

                Assert.DoesNotContain(db.ListCustomers(), c => c.Id == from);
                Assert.Equal(into, db.ListClients().Single(c => c.Id == split.Id).CustomerId);
                Assert.Equal("ダミーA社 量産", db.ListClients().Single(c => c.Id == split.Id).Name); // 名前・フォルダは変えない
                Assert.Equal(into, db.GetSalesProject(parent.Id)!.CustomerId);
                Assert.Equal(into, db.GetSalesProject(child.Id)!.CustomerId);
                Assert.Equal(parent.Revision + 1, db.GetSalesProject(parent.Id)!.Revision); // 開いている画面の古い版での上書きを防ぐ
                Assert.Single(db.ListProjectQuotes(child.Id)); // 関連付けはそのまま
                Assert.Equal(other, db.GetSalesProject(untouched.Id)!.CustomerId);
                var merged = db.ListCustomers().Single(c => c.Id == into);
                Assert.Equal(2, merged.ClientCount);
                Assert.Equal(2, merged.ProjectCount);

                Assert.Throws<InvalidOperationException>(() => db.MergeCustomer(into, into, Now));
                Assert.Throws<InvalidOperationException>(() => db.MergeCustomer(from, into, Now)); // 削除済み
                Assert.Equal(2, db.ListCustomers().Count);
            }
        }

        [Fact]
        public void Workspace_backup_made_at_schema_11_restores_and_upgrades_on_first_open()
        {
            using (var t = new TempDir())
            {
                var workspace = Directory.CreateDirectory(Path.Combine(t.Path, "work")).FullName;
                var dbPath = Path.Combine(t.Path, "app", "anken.db");
                var backups = Directory.CreateDirectory(Path.Combine(t.Path, "backups")).FullName;
                var restores = Directory.CreateDirectory(Path.Combine(t.Path, "restores")).FullName;
                Guid project;
                using (var db = new AnkenDb(dbPath))
                {
                    db.SetSetting("workspace_root", workspace);
                    var client = db.AddClient("ダミーA社　試作");
                    project = db.AddSalesProject("ダミー案件", "見積", "", Now).Id;
                    db.LinkQuoteToProject(project, Quote(db, client.Id, "D-1"), Now);
                }
                Execute(dbPath, BackToV11);
                var package = WorkspaceBackup.Create(dbPath, workspace, Path.Combine(t.Path, "app", "mail-staging"), backups, Now);
                Assert.Equal(11, WorkspaceBackup.Verify(package).Schema);
                var result = WorkspaceBackup.Restore(package, restores, "restored");
                using (var db = new AnkenDb(Path.Combine(result.DataDirectory, "anken.db")))
                {
                    var restored = db.GetSalesProject(project)!;
                    Assert.Equal("ダミーA社", restored.CustomerName);
                    Assert.Equal("見積依頼", restored.Kind);
                }
                Assert.Equal(19L, Scalar(Path.Combine(result.DataDirectory, "anken.db"), "PRAGMA user_version"));
            }
        }

        [Fact]
        public void Saving_project_details_sets_customer_and_due_date_in_one_step_or_not_at_all()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var clientA = db.AddClient("ダミーA社　試作"); var clientB = db.AddClient("ダミーB社　量産");
                var a = clientA.CustomerId!.Value; var b = clientB.CustomerId!.Value;
                var parent = db.AddSalesProject("ダミー親", "見積依頼", "", Now);
                var child = db.AddSalesProject("ダミー子", "価格", "", null, parent.Id, null, Now);
                db.LinkQuoteToProject(child.Id, Quote(db, clientA.Id, "U-1"), Now);

                db.UpdateSalesProject(parent.Id, parent.Revision, "ダミー親2", "増産", "メモ", false, a, new DateTime(2026, 12, 25), Now);
                var saved = db.GetSalesProject(parent.Id)!;
                Assert.Equal(("ダミー親2", "増産", "メモ", (long?)a, (DateTime?)new DateTime(2026, 12, 25)), (saved.Name, saved.Kind, saved.Purpose, saved.CustomerId, saved.DueDate));
                Assert.Equal(a, db.GetSalesProject(child.Id)!.CustomerId); // 子にも付く

                // 子の見積はA社なので、B社への変更は拒否し、名前などの他の項目も変えない
                Assert.Throws<InvalidOperationException>(() => db.UpdateSalesProject(saved.Id, saved.Revision, "ダミー変更", "納期", "", true, b, null, Now));
                var unchanged = db.GetSalesProject(parent.Id)!;
                Assert.Equal(("ダミー親2", false, (long?)a, saved.Revision), (unchanged.Name, unchanged.IsClosed, unchanged.CustomerId, unchanged.Revision));

                // 子の案件は、親と同じ得意先なら他の項目を保存できる。違う得意先は拒否する
                var childNow = db.GetSalesProject(child.Id)!;
                db.UpdateSalesProject(childNow.Id, childNow.Revision, "ダミー子2", "価格", "", false, a, new DateTime(2026, 12, 20), Now);
                childNow = db.GetSalesProject(child.Id)!;
                Assert.Equal(new DateTime(2026, 12, 20), childNow.DueDate);
                Assert.Throws<InvalidOperationException>(() => db.UpdateSalesProject(childNow.Id, childNow.Revision, "ダミー子3", "価格", "", false, null, null, Now));

                Assert.Throws<InvalidOperationException>(() => db.UpdateSalesProject(saved.Id, saved.Revision - 1, "古い版", "", "", false, a, null, Now));
                Assert.Throws<InvalidOperationException>(() => db.UpdateSalesProject(saved.Id, unchanged.Revision, "ダミー", "", "", false, 9999, null, Now));

                db.UpdateSalesProject(unchanged.Id, unchanged.Revision, "ダミー親2", "増産", "メモ", false, a, null, Now); // 期限を外す
                Assert.Null(db.GetSalesProject(parent.Id)!.DueDate);
                Assert.Equal(new[] { child.Id }, db.ListChildProjects(parent.Id).Select(p => p.Id));
                Assert.Empty(db.ListChildProjects(child.Id));
            }
        }

        [Fact]
        public void Project_path_joins_names_from_the_top_project_down()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var top = db.AddSalesProject("ダミー親", "見積依頼", "", Now);
                var child = db.AddSalesProject("ダミー子", "価格", "", null, top.Id, null, Now);
                var grandchild = db.AddSalesProject("ダミー孫", "納期", "", null, child.Id, null, Now);
                var all = db.ListSalesProjects().ToDictionary(p => p.Id);
                Assert.Equal("ダミー親", ProjectPaths.PathOf(top.Id, all));
                Assert.Equal("ダミー親 ＞ ダミー子 ＞ ダミー孫", ProjectPaths.PathOf(grandchild.Id, all));
                Assert.Equal("", ProjectPaths.PathOf(Guid.NewGuid(), all));
                all.Remove(top.Id); // 親が一覧に無いときは、たどれたところまで
                Assert.Equal("ダミー子 ＞ ダミー孫", ProjectPaths.PathOf(grandchild.Id, all));
            }
        }

        [Fact]
        public void Home_search_can_also_look_at_extra_fields_such_as_company_and_project()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var client = db.AddClient("ダミーA社　試作");
                Quote(db, client.Id, "S-1");
                var rows = Home.Build(db.ListAnkens(), db.ListAllAnkenSuppliers(), Now.Date);
                Assert.Empty(Home.Filter(rows, HomeFilter.All, "ダミー親案件"));
                Assert.Single(Home.Filter(rows, HomeFilter.All, "ダミー親案件", r => new[] { "ダミー親案件 ＞ ダミー子" }));
                Assert.Single(Home.Filter(rows, HomeFilter.All, "S-1 ダミー子", r => new[] { "ダミー親案件 ＞ ダミー子" })); // 語ごとに、どの項目に含まれてもよい
                Assert.Empty(Home.Filter(rows, HomeFilter.All, "S-1 別の語", r => new[] { "ダミー親案件" }));
                Assert.Single(Home.Filter(rows, HomeFilter.All, "S-1", r => new[] { "", null! })); // 空の項目は無視する
            }
        }

        [Fact]
        public void Project_deadlines_list_open_projects_due_within_three_days_overdue_first()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var today = Now.Date;
                var top = db.AddSalesProject("ダミー親", "見積依頼", "", null, null, today.AddDays(3), Now);
                db.AddSalesProject("ダミー子 超過", "価格", "", null, top.Id, today.AddDays(-2), Now);
                db.AddSalesProject("ダミー 本日", "納期", "", null, null, today, Now);
                db.AddSalesProject("ダミー 4日後", "納期", "", null, null, today.AddDays(4), Now);
                db.AddSalesProject("ダミー 期限なし", "その他", "", Now);
                var closed = db.AddSalesProject("ダミー 完了", "その他", "", null, null, today.AddDays(-5), Now);
                db.UpdateSalesProject(closed.Id, closed.Revision, closed.Name, closed.Kind, "", true, Now);

                var list = ProjectDeadlines.List(db.ListSalesProjects(), today);
                Assert.Equal(new[] { "ダミー親 ＞ ダミー子 超過", "ダミー 本日", "ダミー親" }, list.Select(d => d.Path).ToArray());
                Assert.Equal(new[] { -2, 0, 3 }, list.Select(d => d.DaysLeft).ToArray());
                Assert.True(list[0].IsOverdue);
                Assert.Equal("▲ 期限超過 2日", list[0].StateText);
                Assert.Equal("● 本日期限", list[1].StateText);
                Assert.Equal("○ あと3日", list[2].StateText);
            }
        }
    }
}
