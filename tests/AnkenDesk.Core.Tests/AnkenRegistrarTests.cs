using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AnkenDesk.Core;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    public class AnkenRegistrarTests
    {
        private static AnkenInput Input(long clientId, string part = "TEST-001", string note = "")
        {
            var input = new AnkenInput
            {
                ClientId = clientId,
                RequestDate = new DateTime(2026, 10, 5),
                PartNumber = part,
                Note = note,
                ReplyDueDate = new DateTime(2026, 10, 12),
            };
            input.Quantities.Add(new QuantityPattern { Kind = "試作", Quantity = 3, Unit = "個" });
            return input;
        }

        [Fact]
        public void 登録すると案件フォルダと15個のサブフォルダができてDBに入る()
        {
            using (var dir = new TempDir())
            using (var db = new AnkenDb(Path.Combine(dir.Path, "a.db")))
            {
                var root = Path.Combine(dir.Path, "ws");
                Directory.CreateDirectory(root);
                var client = db.AddClient("得意先A\u3000試作");
                var reg = new AnkenRegistrar(db, root);

                var rec = reg.Register(Input(client.Id, "TEST-001", "Lot5"));

                var full = Path.Combine(root, "得意先A\u3000試作", "20261005\u3000TEST-001\u3000Lot5");
                Assert.True(Directory.Exists(full));
                var subs = Directory.GetDirectories(full).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToArray();
                Assert.Equal(FolderNames.Subfolders.OrderBy(x => x, StringComparer.Ordinal).ToArray(), subs);
                Assert.Equal(Path.Combine("得意先A\u3000試作", "20261005\u3000TEST-001\u3000Lot5"), rec.FolderPath);
                Assert.Single(db.ListAnkens());
                Assert.Empty(db.ListQuoteProjectLinks());
            }
        }

        [Fact]
        public void 複数品番を同じ親に直接登録しても見積とフォルダは品番別()
        {
            using (var dir = new TempDir())
            using (var db = new AnkenDb(Path.Combine(dir.Path, "a.db")))
            {
                var client = db.AddClient("得意先A");
                var reg = new AnkenRegistrar(db, dir.Path);
                var project = db.AddSalesProject("複数品番の見積", "", "", DateTimeOffset.Now);

                var first = reg.Register(Input(client.Id, "TEST-001"), project.Id);
                var second = reg.Register(Input(client.Id, "TEST-002"), project.Id);

                Assert.Equal(new[] { first.Id, second.Id }, db.ListProjectQuotes(project.Id).Select(q => q.Id).OrderBy(id => id));
                Assert.NotEqual(first.FolderPath, second.FolderPath);
                Assert.All(new[] { first, second }, quote =>
                    Assert.Equal(FolderNames.Subfolders.Length, Directory.GetDirectories(reg.FullPath(quote.FolderPath)).Length));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void 親が見つからないか完了していれば見積とフォルダを残さない(bool closed)
        {
            using (var dir = new TempDir())
            using (var db = new AnkenDb(Path.Combine(dir.Path, "a.db")))
            {
                var client = db.AddClient("得意先A");
                var reg = new AnkenRegistrar(db, dir.Path);
                var input = Input(client.Id);
                var projectId = Guid.NewGuid();
                if (closed)
                {
                    var project = db.AddSalesProject("完了済みの見積", "", "", DateTimeOffset.Now);
                    db.UpdateSalesProject(project.Id, project.Revision, project.Name, project.Kind, project.Purpose, true, DateTimeOffset.Now);
                    projectId = project.Id;
                }

                Assert.Throws<InvalidOperationException>(() => reg.Register(input, projectId));
                Assert.Empty(db.ListAnkens());
                Assert.Empty(db.ListQuoteProjectLinks());
                var path = AnkenRegistrar.RelativePath(client, input.RequestDate, input.PartNumber, input.Note);
                Assert.False(Directory.Exists(reg.FullPath(path)));
            }
        }

        [Fact]
        public void 同名のフォルダがあれば何も作らず例外()
        {
            using (var dir = new TempDir())
            using (var db = new AnkenDb(Path.Combine(dir.Path, "a.db")))
            {
                var root = Path.Combine(dir.Path, "ws");
                Directory.CreateDirectory(root);
                var client = db.AddClient("A");
                var reg = new AnkenRegistrar(db, root);
                reg.Register(Input(client.Id));

                Assert.Throws<DuplicateFolderException>(() => reg.Register(Input(client.Id)));
                Assert.Single(db.ListAnkens());
            }
        }

        [Fact]
        public void 備考を変えれば同じ品番でも登録できる()
        {
            using (var dir = new TempDir())
            using (var db = new AnkenDb(Path.Combine(dir.Path, "a.db")))
            {
                var root = Path.Combine(dir.Path, "ws");
                Directory.CreateDirectory(root);
                var client = db.AddClient("A");
                var reg = new AnkenRegistrar(db, root);

                reg.Register(Input(client.Id));
                reg.Register(Input(client.Id, note: "可動"));

                Assert.Equal(2, db.ListAnkens().Count);
            }
        }

        [Fact]
        public void WorkSpaceのフォルダが無ければ作らずに例外()
        {
            using (var dir = new TempDir())
            using (var db = new AnkenDb(Path.Combine(dir.Path, "a.db")))
            {
                var client = db.AddClient("A");
                var reg = new AnkenRegistrar(db, Path.Combine(dir.Path, "ない"));

                Assert.Throws<DirectoryNotFoundException>(() => reg.Register(Input(client.Id)));
                Assert.False(Directory.Exists(Path.Combine(dir.Path, "ない")));
            }
        }

        [Fact]
        public void 得意先が無ければ例外でフォルダも作らない()
        {
            using (var dir = new TempDir())
            using (var db = new AnkenDb(Path.Combine(dir.Path, "a.db")))
            {
                var root = Path.Combine(dir.Path, "ws");
                Directory.CreateDirectory(root);
                var reg = new AnkenRegistrar(db, root);

                Assert.Throws<InvalidOperationException>(() => reg.Register(Input(999)));
                Assert.Empty(Directory.GetDirectories(root));
            }
        }

        [Fact]
        public void 品番が空なら例外でフォルダも作らない()
        {
            using (var dir = new TempDir())
            using (var db = new AnkenDb(Path.Combine(dir.Path, "a.db")))
            {
                var root = Path.Combine(dir.Path, "ws");
                Directory.CreateDirectory(root);
                var client = db.AddClient("A");
                var reg = new AnkenRegistrar(db, root);

                Assert.Throws<ArgumentException>(() => reg.Register(Input(client.Id, " ")));
                Assert.Empty(Directory.GetDirectories(root));
            }
        }

        [Fact]
        public void A_registered_part_becomes_a_quote_in_the_same_project_only_after_success()
        {
            using (var dir = new TempDir())
            using (var db = new AnkenDb(Path.Combine(dir.Path, "a.db")))
            {
                var client = db.AddClient("ダミー得意先");
                var now = DateTimeOffset.Now;
                var project = db.AddSalesProject("ダミー案件", "見積", "", client.CustomerId, null, null, now);
                var source = db.AddProjectPart(project.Id, "0012", "ダミー品名", now);
                var next = db.AddProjectPart(project.Id, "0013", "次の品番", now);
                var reg = new AnkenRegistrar(db, dir.Path);
                var input = Input(client.Id, source.PartNumber);
                input.PartName = source.PartName;
                var quote = reg.RegisterProjectPart(input, source);

                Assert.Equal(quote.Id, Assert.Single(db.ListProjectQuotes(project.Id)).Id);
                Assert.Equal("0012", quote.PartNumber);
                Assert.Equal(source.PartName, quote.PartName);
                Assert.Equal(next.Id, Assert.Single(db.ListProjectParts(project.Id)).Id);
                Assert.Equal(15, Directory.GetDirectories(reg.FullPath(quote.FolderPath)).Length);
                var retry = Input(client.Id, source.PartNumber, "再試行");
                Assert.Throws<InvalidOperationException>(() => reg.RegisterProjectPart(retry, source));
                Assert.False(reg.FolderExists(AnkenRegistrar.RelativePath(client, retry.RequestDate, retry.PartNumber, retry.Note)));
            }
        }

        [Theory]
        [InlineData("別得意先")]
        [InlineData("完了済み")]
        [InlineData("品番不一致")]
        public void Invalid_conversion_keeps_the_part_and_removes_the_new_folder(string failure)
        {
            using (var dir = new TempDir())
            using (var db = new AnkenDb(Path.Combine(dir.Path, "a.db")))
            {
                var mainClient = db.AddClient("ダミー得意先A");
                var client = failure == "別得意先" ? db.AddClient("ダミー得意先B") : mainClient;
                var now = DateTimeOffset.Now;
                var project = db.AddSalesProject("ダミー案件", "見積", "", mainClient.CustomerId, null, null, now);
                var source = db.AddProjectPart(project.Id, "DUMMY-A", "", now);
                if (failure == "完了済み")
                    db.UpdateSalesProject(project.Id, project.Revision, project.Name, project.Kind, project.Purpose, true, now);
                var input = Input(client.Id, failure == "品番不一致" ? "DUMMY-B" : source.PartNumber);
                var reg = new AnkenRegistrar(db, dir.Path);

                if (failure == "品番不一致") Assert.Throws<ArgumentException>(() => reg.RegisterProjectPart(input, source));
                else Assert.Throws<InvalidOperationException>(() => reg.RegisterProjectPart(input, source));
                Assert.Empty(db.ListAnkens());
                Assert.Equal(source.Id, Assert.Single(db.ListProjectParts(project.Id)).Id);
                Assert.Empty(Directory.GetDirectories(Path.Combine(dir.Path, client.Name)));
            }
        }

        [Fact]
        public async Task Concurrent_registration_cannot_remove_the_successfully_created_folder()
        {
            using (var dir = new TempDir())
            using (var db = new AnkenDb(Path.Combine(dir.Path, "a.db")))
            {
                var client = db.AddClient("ダミー得意先");
                var reg = new AnkenRegistrar(db, dir.Path);
                bool Register()
                {
                    try { reg.Register(Input(client.Id)); return true; }
                    catch (DuplicateFolderException) { return false; }
                }
                var results = await Task.WhenAll(Task.Run(Register), Task.Run(Register));
                Assert.Single(results.Where(result => result));
                var quote = Assert.Single(db.ListAnkens());
                Assert.Equal(15, Directory.GetDirectories(reg.FullPath(quote.FolderPath)).Length);
                Assert.Single(Directory.GetDirectories(Path.Combine(dir.Path, client.Name)));
            }
        }
    }
}
