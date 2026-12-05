using System;
using System.IO;
using System.Linq;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    public sealed class SalesProjectTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 5, 18, 0, 0, TimeSpan.FromHours(9));

        private static AnkenRecord Quote(AnkenDb db, long clientId, string part)
        {
            var input = new AnkenInput { ClientId = clientId, PartNumber = part, PartName = "ダミー部品",
                RequestDate = Now.Date, ReplyDueDate = Now.Date.AddDays(7) };
            input.Quantities.Add(new QuantityPattern { Kind = "試作", Quantity = 10, Unit = "個" });
            return db.InsertAnken(input, "既存分類/20261205　" + part);
        }

        [Fact]
        public void Name_only_projects_have_stable_distinct_ids_and_survive_reopening()
        {
            using (var t = new TempDir())
            {
                var path = Path.Combine(t.Path, "a.db");
                Guid id;
                using (var db = new AnkenDb(path))
                {
                    var first = db.AddSalesProject("  ダミー案件  ", "", "", Now);
                    id = first.Id;
                    Assert.NotEqual(id, db.AddSalesProject("ダミー案件", "", "", Now).Id);
                    Assert.Empty(db.ListAnkens());
                }
                using (var db = new AnkenDb(path))
                {
                    var saved = db.GetSalesProject(id)!;
                    Assert.Equal("ダミー案件", saved.Name);
                    Assert.Equal(Now, saved.CreatedAt);
                    Assert.Equal(0, saved.QuoteCount);
                    Assert.False(saved.IsClosed);
                }
            }
        }

        [Fact]
        public void Ten_parts_three_suppliers_keep_partial_answers_prices_and_versions_when_grouped()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var client = db.AddClient("ダミー得意先");
                var suppliers = Enumerable.Range(1, 3).Select(i => db.AddSupplier("ダミー調達先" + i, "D" + i, "", "")).ToArray();
                var quotes = Enumerable.Range(1, 10).Select(i => Quote(db, client.Id, "DUMMY-" + i.ToString("D3"))).ToArray();
                for (var i = 0; i < quotes.Length; i++)
                    db.AddSupplierToAnken(quotes[i].Id, suppliers[i < 3 ? 0 : i < 7 ? 1 : 2].Id);
                var part = quotes[0];
                var pattern = Assert.Single(db.ListQuantities(part.Id));
                var answer = Assert.Single(db.ListAnkenSuppliers(part.Id));
                answer.ReceivedAt = Now.Date; answer.Note = "初版";
                db.SaveSupplierAnswer(answer, new[] { new Quote { SupplierId = answer.SupplierId, PatternId = pattern.Id, UnitPrice = 100m } });
                answer.Note = "改訂";
                db.SaveNewVersion(answer, new[] { new Quote { SupplierId = answer.SupplierId, PatternId = pattern.Id, UnitPrice = 95m } }, true, "D1　旧見積.pdf");
                db.SaveClientPrices(part.Id, new[] { new ClientPrice { PatternId = pattern.Id, AdoptedSupplierId = answer.SupplierId, SellingPrice = 150m } });
                var project = db.AddSalesProject("ダミー10品番案件", "見積", "3社へ依頼", Now);
                foreach (var quote in quotes) db.LinkQuoteToProject(project.Id, quote.Id, Now);

                Assert.Equal(quotes.Select(q => q.Id).OrderBy(id => id), db.ListProjectQuotes(project.Id).Select(q => q.Id).OrderBy(id => id));
                Assert.Equal(10, db.GetSalesProject(project.Id)!.QuoteCount);
                Assert.Equal(new[] { 3, 4, 3 }, suppliers.Select(s => quotes.Count(q => db.ListAnkenSuppliers(q.Id).Single().SupplierId == s.Id)).ToArray());
                Assert.Single(quotes, q => db.ListAnkenSuppliers(q.Id).Single().IsAnswered);
                Assert.Equal(95m, Assert.Single(db.ListQuotes(part.Id)).UnitPrice);
                Assert.Equal(100m, Assert.Single(db.ListAnswerHistory(part.Id, answer.SupplierId)).Quotes.Single().UnitPrice);
                Assert.Equal(150m, Assert.Single(db.ListClientPrices(part.Id)).SellingPrice);
                Assert.Equal(pattern.Id, db.ListQuantities(part.Id).Single().Id);
            }
        }

        [Fact]
        public void Relinking_is_idempotent_and_reparenting_requires_explicit_unlink()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var quote = Quote(db, db.AddClient("ダミー").Id, "DUMMY-001");
                var first = db.AddSalesProject("親A", "", "", Now);
                var second = db.AddSalesProject("親B", "", "", Now);
                db.LinkQuoteToProject(first.Id, quote.Id, Now);
                db.LinkQuoteToProject(first.Id, quote.Id, Now.AddMinutes(1));
                Assert.Single(db.ListQuoteProjectLinks());
                Assert.Throws<InvalidOperationException>(() => db.LinkQuoteToProject(second.Id, quote.Id, Now));
                Assert.False(db.UnlinkQuoteFromProject(second.Id, quote.Id));
                Assert.Equal(first.Id, db.ListQuoteProjectLinks()[quote.Id]);
                Assert.True(db.UnlinkQuoteFromProject(first.Id, quote.Id));
                db.LinkQuoteToProject(second.Id, quote.Id, Now);
                Assert.Equal(second.Id, db.ListQuoteProjectLinks()[quote.Id]);
                Assert.Equal(quote.FolderPath, Assert.Single(db.ListAnkens()).FolderPath);
            }
        }

        [Fact]
        public void Stale_edits_are_rejected_and_closing_or_reopening_parent_does_not_change_quote_state()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var quote = Quote(db, db.AddClient("ダミー").Id, "DUMMY-001");
                var project = db.AddSalesProject("親", "増産", "", Now);
                db.LinkQuoteToProject(project.Id, quote.Id, Now);
                db.UpdateSalesProject(project.Id, project.Revision, "変更", "増産", "暫定の目的", true, Now.AddHours(1));
                Assert.Throws<InvalidOperationException>(() => db.UpdateSalesProject(project.Id, project.Revision, "古い画面の編集", "", "", false, Now));
                var saved = db.GetSalesProject(project.Id)!;
                Assert.True(saved.IsClosed);
                Assert.Equal("変更", saved.Name);
                db.UpdateSalesProject(saved.Id, saved.Revision, saved.Name, saved.Kind, saved.Purpose, false, Now.AddHours(2));
                Assert.False(db.GetSalesProject(project.Id)!.IsClosed);
                Assert.Equal(quote.Status, Assert.Single(db.ListAnkens()).Status);
                Assert.Equal(quote.FolderPath, Assert.Single(db.ListAnkens()).FolderPath);
            }
        }

        [Fact]
        public void Unknown_ids_and_invalid_text_create_no_orphan_links_or_projects()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                Assert.Throws<ArgumentException>(() => db.AddSalesProject(" ", "", "", Now));
                Assert.Throws<ArgumentException>(() => db.AddSalesProject(new string('x', 201), "", "", Now));
                Assert.Empty(db.ListSalesProjects());
                var project = db.AddSalesProject("親", "", "", Now);
                Assert.Throws<InvalidOperationException>(() => db.LinkQuoteToProject(project.Id, 9999, Now));
                var quote = Quote(db, db.AddClient("ダミー").Id, "DUMMY-001");
                Assert.Throws<InvalidOperationException>(() => db.LinkQuoteToProject(Guid.NewGuid(), quote.Id, Now));
                Assert.Empty(db.ListQuoteProjectLinks());
                Assert.Single(db.ListAnkens());
            }
        }

        [Fact]
        public void Links_survive_reopening_and_project_edits_leave_the_original_file_unchanged()
        {
            using (var t = new TempDir())
            {
                var path = Path.Combine(t.Path, "a.db");
                var original = Path.Combine(t.Path, "dummy-original.txt");
                File.WriteAllText(original, "ダミー原本の内容");
                var bytes = File.ReadAllBytes(original);
                var modifiedAt = File.GetLastWriteTimeUtc(original);
                Guid projectId;
                long quoteId;
                using (var db = new AnkenDb(path))
                {
                    var quote = Quote(db, db.AddClient("ダミー").Id, "DUMMY-001");
                    quoteId = quote.Id;
                    var project = db.AddSalesProject("初期名", "", "", Now);
                    projectId = project.Id;
                    db.LinkQuoteToProject(project.Id, quote.Id, Now);
                    db.UpdateSalesProject(project.Id, project.Revision, "変更後の名前", "価格", "確認中", true, Now.AddHours(1));
                }
                using (var db = new AnkenDb(path))
                {
                    Assert.Equal(quoteId, Assert.Single(db.ListProjectQuotes(projectId)).Id);
                    Assert.Equal(projectId, db.ListQuoteProjectLinks()[quoteId]);
                    Assert.Equal("変更後の名前", db.GetSalesProject(projectId)!.Name);
                }
                Assert.Equal(bytes, File.ReadAllBytes(original));
                Assert.Equal(modifiedAt, File.GetLastWriteTimeUtc(original));
            }
        }
    }
}
