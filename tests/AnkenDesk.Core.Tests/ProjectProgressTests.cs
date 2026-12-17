using System;
using System.IO;
using System.Linq;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    public sealed class ProjectProgressTests
    {
        private static readonly DateTime Today = new DateTime(2026, 12, 6);
        private static readonly DateTimeOffset Now = new DateTimeOffset(Today, TimeSpan.FromHours(9));

        private sealed class Fixture : IDisposable
        {
            private readonly TempDir _dir = new TempDir();
            public AnkenDb Db { get; }
            public SalesProject Project { get; }
            public long ClientId { get; }
            public Fixture()
            {
                Db = new AnkenDb(Path.Combine(_dir.Path, "dummy.db"));
                ClientId = Db.AddClient("ダミー得意先").Id;
                Project = Db.AddSalesProject("ダミー親", "見積", "目的は変更しない", Now);
            }
            public AnkenRecord Quote(string part, int due = -1, bool link = true)
            {
                var input = new AnkenInput { ClientId = ClientId, PartNumber = part, PartName = "ダミー部品",
                    RequestDate = Today.AddDays(-10), ReplyDueDate = Today.AddDays(due) };
                input.Quantities.Add(new QuantityPattern { Kind = "試作", Quantity = 10, Unit = "個" });
                var q = Db.InsertAnken(input, "ダミー/" + part);
                if (link) Db.LinkQuoteToProject(Project.Id, q.Id, Now);
                return q;
            }
            public AnkenSupplier Supplier(AnkenRecord quote, string name, bool sent = true)
            {
                var s = Db.ListSuppliers().FirstOrDefault(x => x.Name == name) ?? Db.AddSupplier(name, name, "", "");
                Db.AddSupplierToAnken(quote.Id, s.Id);
                var answer = Db.ListAnkenSuppliers(quote.Id).Single(x => x.SupplierId == s.Id);
                answer.SentAt = sent ? Today.AddDays(-5) : (DateTime?)null;
                Db.SaveSupplierAnswer(answer, Array.Empty<Quote>());
                return answer;
            }
            public ProjectProgress Read() => Db.ListProjectProgress(Today).Single(x => x.Project.Id == Project.Id);
            public void Dispose() { Db.Dispose(); _dir.Dispose(); }
        }

        [Fact]
        public void Ten_parts_three_suppliers_keep_partial_answer_and_customer_submission_separate()
        {
            using (var f = new Fixture())
            {
                var quotes = Enumerable.Range(0, 10).Select(i => f.Quote("DUMMY-" + i)).ToArray();
                for (var i = 0; i < 10; i++) f.Supplier(quotes[i], i < 3 ? "ダミーA" : i < 7 ? "ダミーB" : "ダミーC");
                var a = f.Db.ListAnkenSuppliers(quotes[0].Id).Single();
                a.ReceivedAt = Today;
                f.Db.SaveSupplierAnswer(a, Array.Empty<Quote>());
                f.Db.SetAnkenStatus(quotes[1].Id, AnkenStatus.Submitted);
                var p = f.Read();
                Assert.Equal(10, p.QuoteCount);
                Assert.Equal(new[] { 3, 4, 3 }, p.Details.GroupBy(d => d.SupplierName).OrderBy(g => g.Key).Select(g => g.Count()));
                Assert.Equal(1, p.Answered); Assert.Equal(9, p.Pending);
                Assert.Equal(1, p.Submitted); Assert.Equal(9, p.ReminderPairs);
                Assert.DoesNotContain(p.ReminderCandidates, r => r.Anken.Id == quotes[0].Id);
                Assert.Equal(AnkenStatus.InProgress, p.Quotes.Single(q => q.Anken.Id == quotes[0].Id).Anken.Status);
            }
        }

        [Fact]
        public void Batch_supplier_assignment_keeps_existing_answers_and_updates_only_selected_quotes()
        {
            using (var f = new Fixture())
            {
                var existing = f.Quote("DUMMY-001");
                var fresh = f.Quote("DUMMY-002");
                var unselected = f.Quote("DUMMY-003");
                var answer = f.Supplier(existing, "ダミーA");
                var otherSupplier = f.Supplier(fresh, "ダミーB");
                answer.ReceivedAt = Today;
                var patternId = f.Db.ListQuantities(existing.Id).Single().Id;
                f.Db.SaveSupplierAnswer(answer, new[] { new Quote { SupplierId = answer.SupplierId, PatternId = patternId, UnitPrice = 120m } });

                var selected = new[] { existing.Id, fresh.Id, fresh.Id };
                Assert.Equal(1, f.Db.AddSupplierToProjectQuotes(f.Project.Id, answer.SupplierId, selected));
                Assert.Equal(0, f.Db.AddSupplierToProjectQuotes(f.Project.Id, answer.SupplierId, selected));

                var original = Assert.Single(f.Db.ListAnkenSuppliers(existing.Id));
                Assert.Equal(answer.SentAt, original.SentAt);
                Assert.Equal(Today, original.ReceivedAt);
                Assert.Equal(120m, Assert.Single(f.Db.ListQuotes(existing.Id)).UnitPrice);
                var freshSuppliers = f.Db.ListAnkenSuppliers(fresh.Id);
                var added = Assert.Single(freshSuppliers, s => s.SupplierId == answer.SupplierId);
                Assert.Null(added.SentAt);
                Assert.Null(added.ReceivedAt);
                Assert.Contains(freshSuppliers, s => s.SupplierId == otherSupplier.SupplierId);
                Assert.Empty(f.Db.ListAnkenSuppliers(unselected.Id));
                Assert.Equal(1, f.Read().Unsent);
                Assert.DoesNotContain(f.Read().Details, row => row.Quote.Id == fresh.Id && row.Supplier?.SupplierId == answer.SupplierId && row.CanRemind);
            }
        }

        [Fact]
        public void Batch_supplier_assignment_rolls_back_if_a_selected_quote_belongs_to_a_child()
        {
            using (var f = new Fixture())
            {
                var parentQuote = f.Quote("DUMMY-PARENT");
                var childQuote = f.Quote("DUMMY-CHILD", link: false);
                var child = f.Db.AddSalesProject("ダミーの子案件", "見積", "", null, f.Project.Id, null, Now);
                f.Db.LinkQuoteToProject(child.Id, childQuote.Id, Now);
                var supplier = f.Db.AddSupplier("ダミーA", "", "", "");
                Assert.Throws<InvalidOperationException>(() => f.Db.AddSupplierToProjectQuotes(
                    f.Project.Id, supplier.Id, new[] { parentQuote.Id, childQuote.Id }));
                Assert.Empty(f.Db.ListAnkenSuppliers(parentQuote.Id));
                Assert.Empty(f.Db.ListAnkenSuppliers(childQuote.Id));
            }
        }

        [Fact]
        public void Batch_supplier_assignment_requires_selection_live_supplier_and_open_project()
        {
            using (var f = new Fixture())
            {
                var quote = f.Quote("DUMMY-001");
                var ids = new[] { quote.Id };
                var supplier = f.Db.AddSupplier("ダミーA", "", "", "");
                Assert.Throws<ArgumentException>(() => f.Db.AddSupplierToProjectQuotes(f.Project.Id, supplier.Id, Array.Empty<long>()));
                Assert.Throws<InvalidOperationException>(() => f.Db.AddSupplierToProjectQuotes(f.Project.Id, supplier.Id + 1, ids));
                var project = f.Db.GetSalesProject(f.Project.Id)!;
                f.Db.CloseSalesProject(project.Id, project.Revision, ProjectOutcomes.Other, "", "", Now);
                Assert.Throws<InvalidOperationException>(() => f.Db.AddSupplierToProjectQuotes(project.Id, supplier.Id, ids));
                Assert.Empty(f.Db.ListAnkenSuppliers(quote.Id));
            }
        }

        [Fact]
        public void Supplier_drafts_include_only_that_suppliers_pending_parts_in_the_selected_project()
        {
            using (var f = new Fixture())
            {
                var a = f.Db.AddSupplier("ダミーA", "共通略称", "a@example.invalid", "");
                var b = f.Db.AddSupplier("ダミーB", "共通略称", "b@example.invalid", "");
                var shared = f.Quote("DUMMY-SHARED");
                f.Supplier(shared, a.Name);
                f.Supplier(shared, b.Name);
                f.Supplier(f.Quote("DUMMY-ONLY-A"), a.Name);
                f.Supplier(f.Quote("DUMMY-ONLY-B"), b.Name);
                var answered = f.Supplier(f.Quote("DUMMY-ANSWERED"), a.Name);
                answered.ReceivedAt = Today;
                f.Db.SaveSupplierAnswer(answered, Array.Empty<Quote>());
                f.Supplier(f.Quote("DUMMY-UNRELATED", link: false), a.Name);
                f.Supplier(f.Quote("DUMMY-UNSENT"), a.Name, sent: false);
                f.Supplier(f.Quote("DUMMY-LATER", due: 4), a.Name);
                var declined = f.Quote("DUMMY-DECLINED");
                f.Supplier(declined, a.Name);
                f.Db.SetSupplierResponse(declined.Id, a.Id, ResponseStatus.Declined, null, "");

                var progress = f.Read();
                var suppliers = f.Db.ListSuppliers();
                var drafts = SupplierReminderDraft.ForProject(progress, suppliers);
                Assert.Equal(new[] { a.Id, b.Id }, drafts.Select(draft => draft.SupplierId));
                var message = drafts[0].Confirm(progress, suppliers);
                Assert.Equal(2, drafts[0].Count);
                Assert.Equal(a.Email, message.ToAddress);
                Assert.Empty(message.CcAddress);
                Assert.Empty(message.Attachments);
                Assert.Contains("DUMMY-SHARED", message.Body);
                Assert.Contains("DUMMY-ONLY-A", message.Body);
                Assert.Contains("2026/12/01", message.Body);
                foreach (var excluded in new[] { b.Name, b.Email, "DUMMY-ONLY-B", "DUMMY-ANSWERED", "DUMMY-UNRELATED",
                    "DUMMY-UNSENT", "DUMMY-LATER", "DUMMY-DECLINED", "ダミー得意先", "ダミー親" })
                    Assert.DoesNotContain(excluded, message.Body);
                Assert.Contains("DUMMY-ONLY-B", drafts[1].Body);
                Assert.DoesNotContain("DUMMY-ONLY-A", drafts[1].Body);
            }
        }

        [Fact]
        public void Supplier_drafts_require_a_fresh_preview_after_answer_address_or_scope_changes()
        {
            using (var f = new Fixture())
            {
                var master = f.Db.AddSupplier("ダミーA", "", "a@example.invalid", "");
                var first = f.Supplier(f.Quote("DUMMY-FIRST"), master.Name);
                var second = f.Quote("DUMMY-SECOND");
                f.Supplier(second, master.Name);
                var shown = SupplierReminderDraft.ForProject(f.Read(), f.Db.ListSuppliers()).Single();
                first.ReceivedAt = Today;
                f.Db.SaveSupplierAnswer(first, Array.Empty<Quote>());
                Assert.Throws<InvalidOperationException>(() => shown.Confirm(f.Read(), f.Db.ListSuppliers()));

                shown = SupplierReminderDraft.ForProject(f.Read(), f.Db.ListSuppliers()).Single();
                master.Email = "updated@example.invalid";
                f.Db.UpdateSupplier(master);
                Assert.Throws<InvalidOperationException>(() => shown.Confirm(f.Read(), f.Db.ListSuppliers()));

                var invalid = new Supplier { Id = master.Id, Name = master.Name, Email = "a@example.invalid,別の連絡先" };
                var noAddress = SupplierReminderDraft.ForProject(f.Read(), new[] { invalid }).Single();
                Assert.False(noAddress.HasValidAddress);
                Assert.Throws<InvalidOperationException>(() => noAddress.Confirm(f.Read(), new[] { invalid }));

                shown = SupplierReminderDraft.ForProject(f.Read(), f.Db.ListSuppliers()).Single();
                f.Db.UnlinkQuoteFromProject(f.Project.Id, second.Id);
                Assert.Throws<InvalidOperationException>(() => shown.Confirm(f.Read(), f.Db.ListSuppliers()));
                Assert.Empty(SupplierReminderDraft.ForProject(f.Read(), f.Db.ListSuppliers()));
            }
        }

        [Theory]
        [InlineData(-1, -1, true)]
        [InlineData(-1, 0, false)]
        [InlineData(-1, 1, false)]
        [InlineData(0, -1, true)]
        [InlineData(1, -1, true)]
        [InlineData(2, -1, false)]
        public void Reminder_deadline_and_promised_date_follow_existing_home_rules(int due, int promise, bool expected)
        {
            using (var f = new Fixture())
            {
                var q = f.Quote("DUMMY", due);
                var s = f.Supplier(q, "ダミーA");
                f.Db.SetSupplierResponse(q.Id, s.SupplierId, ResponseStatus.Considering, Today.AddDays(promise), "");
                var p = f.Read();
                Assert.Equal(expected, p.Details.Single().CanRemind);
                Assert.Equal(Today.AddDays(promise), p.Details.Single().PromisedDate);
                Assert.Equal("検討中", p.Details.Single().Response);
                Assert.Equal(expected ? 1 : 0, p.ReminderPairs);
            }
        }

        [Fact]
        public void Unsent_declined_and_answered_rows_are_not_reminder_recipients()
        {
            using (var f = new Fixture())
            {
                var q = f.Quote("DUMMY");
                f.Supplier(q, "未送付", false);
                var declined = f.Supplier(q, "辞退先");
                f.Db.SetSupplierResponse(q.Id, declined.SupplierId, ResponseStatus.Declined, null, "ダミー理由");
                var answered = f.Supplier(q, "回答先");
                answered.ReceivedAt = Today;
                f.Db.SaveSupplierAnswer(answered, Array.Empty<Quote>());
                // 古い辞退フラグより受領日が優先される。
                f.Db.SetSupplierResponse(q.Id, answered.SupplierId, ResponseStatus.Declined, null, "旧記録");
                var eligible = f.Supplier(q, "催促先");
                var p = f.Read();
                Assert.Equal(1, p.Answered); Assert.Equal(1, p.Declined); Assert.Equal(2, p.Pending);
                Assert.Equal(1, p.Unsent); Assert.Equal(1, p.ReminderPairs);
                Assert.Equal(eligible.SupplierId, p.ReminderCandidates.Single().RemindSupplierIds.Single());
                Assert.Equal("回答受領済み", p.Details.Single(d => d.SupplierName == "回答先").Response);
            }
        }

        [Theory]
        [InlineData(AnkenStatus.Won)]
        [InlineData(AnkenStatus.Lost)]
        [InlineData(AnkenStatus.OnHold)]
        public void Closed_child_keeps_history_visible_but_leaves_action_counts(string status)
        {
            using (var f = new Fixture())
            {
                var q = f.Quote("DUMMY"); f.Supplier(q, "ダミーA");
                f.Db.SetAnkenStatus(q.Id, status);
                var p = f.Read();
                Assert.Equal(status, p.Details.Single().QuoteStatus);
                Assert.Equal(1, p.Pending); Assert.Equal(0, p.OverdueQuotes);
                Assert.Empty(p.ReminderCandidates); Assert.False(p.Details.Single().CanRemind);
            }
        }

        [Fact]
        public void Closing_parent_suppresses_reminders_without_changing_child_then_reopening_restores_them()
        {
            using (var f = new Fixture())
            {
                var q = f.Quote("DUMMY"); f.Supplier(q, "ダミーA");
                f.Db.UpdateSalesProject(f.Project.Id, f.Project.Revision, "ダミー親", "見積", "目的は変更しない", true, Now);
                var closed = f.Read();
                Assert.Equal(1, closed.Pending); Assert.Equal(0, closed.OverdueQuotes); Assert.Equal(0, closed.ReminderPairs);
                Assert.Equal(AnkenStatus.InProgress, f.Db.GetAnken(q.Id)!.Status);
                f.Db.UpdateSalesProject(closed.Project.Id, closed.Project.Revision, closed.Project.Name, "見積", closed.Project.Purpose, false, Now);
                Assert.Equal(1, f.Read().ReminderPairs);
            }
        }

        [Fact]
        public void Empty_parents_unregistered_suppliers_and_unlinked_quotes_are_not_hidden_or_cross_counted()
        {
            using (var f = new Fixture())
            {
                Assert.Empty(f.Read().Details); Assert.Equal(0, f.Read().QuoteCount);
                var linked = f.Quote("DUMMY-LINKED");
                var orphan = f.Quote("DUMMY-UNLINKED", link: false); f.Supplier(orphan, "ダミーA");
                var p = f.Read();
                Assert.Equal(linked.Id, p.Details.Single().Quote.Id);
                Assert.Null(p.Details.Single().Supplier); Assert.Equal(1, p.WithoutSupplier);
                Assert.Equal(0, p.Pending); Assert.Empty(p.ReminderCandidates);
                f.Db.UnlinkQuoteFromProject(f.Project.Id, linked.Id);
                Assert.Empty(f.Read().Details);
                Assert.Equal(2, f.Db.ListAnkens().Count);
            }
        }

        [Fact]
        public void Price_inputs_do_not_imply_answers_and_refresh_reads_latest_dates_without_mutation()
        {
            using (var f = new Fixture())
            {
                var q = f.Quote("DUMMY"); var s = f.Supplier(q, "ダミーA");
                var pattern = f.Db.ListQuantities(q.Id).Single();
                f.Db.SaveSupplierAnswer(s, new[] { new Quote { PatternId = pattern.Id, SupplierId = s.SupplierId, UnitPrice = 100m } });
                f.Db.SaveClientPrices(q.Id, new[] { new ClientPrice { PatternId = pattern.Id, SellingPrice = 150m, AdoptedSupplierId = s.SupplierId } });
                var first = f.Read();
                Assert.Equal(0, first.Answered); Assert.Equal(0, first.Submitted);
                s.ReceivedAt = Today; s.ValidUntil = Today.AddDays(7); s.Note = "ダミー補足";
                f.Db.SaveSupplierAnswer(s, new[] { new Quote { PatternId = pattern.Id, SupplierId = s.SupplierId, UnitPrice = 100m } });
                var latest = f.Read();
                Assert.Equal(1, latest.Answered); Assert.Equal(0, latest.Submitted);
                Assert.Empty(latest.ReminderCandidates);
                Assert.Equal(Today.AddDays(7), latest.Details.Single().Supplier!.ValidUntil);
                Assert.Equal("ダミー補足", latest.Details.Single().Supplier!.Note);
                Assert.Equal(q.FolderPath, latest.Quotes.Single().Anken.FolderPath);
                Assert.Equal(f.Project.Revision, latest.Project.Revision);
                Assert.Equal(100m, f.Db.ListQuotes(q.Id).Single().UnitPrice);
                Assert.Equal(150m, f.Db.ListClientPrices(q.Id).Single().SellingPrice);
                Assert.Equal(0, first.Answered); // 旧表示はスナップショット。更新で書き換えない。
            }
        }

        [Fact]
        public void Same_named_parents_and_suppliers_on_multiple_parts_use_ids_without_duplicates()
        {
            using (var f = new Fixture())
            {
                var second = f.Db.AddSalesProject(f.Project.Name, "見積", "", Now);
                var a = f.Quote("DUMMY-A"); var b = f.Quote("DUMMY-B");
                f.Supplier(a, "ダミーA"); f.Supplier(a, "ダミーB"); f.Supplier(b, "ダミーA");
                var p = f.Read();
                Assert.Equal(2, p.QuoteCount); Assert.Equal(3, p.Pending); Assert.Equal(3, p.ReminderPairs);
                Assert.Equal(2, p.OverdueQuotes); // 相見積2社で品番数が増えない。
                Assert.Empty(f.Db.ListProjectProgress(Today).Single(x => x.Project.Id == second.Id).Details);
                Assert.Equal(3, p.Details.Select(d => (d.Quote.Id, d.Supplier!.SupplierId)).Distinct().Count());
            }
        }
    }
}
