using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnkenDesk.Core;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>ホームの「新着のメール」：追跡で保存したメールを、案件ごと・メール単位に数える（ダミーデータのみ）。</summary>
    public sealed class HomeNewMailTests
    {
        private static readonly DateTimeOffset T0 = new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.Zero);

        private static InboundMail Mail(string id, string conversation, DateTimeOffset received)
        {
            var mail = new InboundMail { EntryId = "entry-" + id, StoreId = "dummy-store", FolderId = "inbox", InternetMessageId = id,
                Subject = "ダミー " + id, SenderAddress = "dummy@example.invalid", ConversationId = conversation,
                ReceivedAt = received.UtcDateTime, SentAt = received.UtcDateTime };
            mail.Attachments.Add(new InboundAttachment { Index = 1, FileName = "dummy.txt", Size = 8 }); // 添付は数えない
            return mail;
        }

        [Fact]
        public void New_tracked_mails_are_counted_per_project_and_per_mail_until_seen()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var store = new LocalDocumentStore(Path.Combine(t.Path, "store"));
                var source = new FakeSource();
                var stage = Path.Combine(t.Path, "stage");
                var a = db.AddSalesProject("ダミー案件A", "技術", "", T0.AddDays(-10));
                var b = db.AddSalesProject("ダミー案件B", "技術", "", T0.AddDays(-10));
                source.Mails.Add(Mail("<a-1>", "thread-a", T0.AddMinutes(10)));
                db.AddMailWatch(a.Id, source.Mails[0], T0.AddDays(-30));

                // 初めて見るときは、今までの分を新着にしない
                Assert.Empty(HomeNewMail.Collect(db, store, T0));
                Assert.NotNull(db.GetSetting(HomeNewMail.SeenAllKey));

                source.Mails.Add(Mail("<a-2>", "thread-a", T0.AddMinutes(20)));
                Assert.Empty(MailTrackingEngine.Sync(db, store, source, stage, T0.AddHours(1)).Errors);
                var groups = HomeNewMail.Collect(db, store, T0.AddHours(2));
                var only = Assert.Single(groups);
                Assert.Equal(a.Id, only.ProjectId);
                Assert.Equal(2, only.Count); // 原本・検索用本文・添付があっても、メール2通として数える

                // 手で取り込んだ資料は新着のメールにしない
                var manual = Path.Combine(t.Path, "manual.txt");
                File.WriteAllText(manual, "dummy");
                var receipt = store.Receive(manual, Guid.NewGuid(), T0.AddHours(2));
                store.AssignInitially(receipt.Id, a, "その他", "ダミーの手動取り込み", T0.AddHours(2));
                Assert.Equal(2, HomeNewMail.Collect(db, store, T0.AddHours(2)).Single().Count);

                // 案件の資料を開いた（見た）ら、その案件の分は消える
                HomeNewMail.MarkProjectSeen(db, a.Id, T0.AddHours(3));
                Assert.Empty(HomeNewMail.Collect(db, store, T0.AddHours(3)));

                // 見た後に来た分だけが新着になる。案件ごとに分け、新しいものが来た案件を先にする
                source.Mails.Add(Mail("<a-3>", "thread-a", T0.AddHours(3)));
                Assert.Empty(MailTrackingEngine.Sync(db, store, source, stage, T0.AddHours(4)).Errors);
                source.Mails.Add(Mail("<b-1>", "thread-b", T0.AddHours(4)));
                db.AddMailWatch(b.Id, source.Mails[3], T0.AddDays(-30));
                Assert.Empty(MailTrackingEngine.Sync(db, store, source, stage, T0.AddHours(5)).Errors);
                groups = HomeNewMail.Collect(db, store, T0.AddHours(5));
                Assert.Equal(new[] { b.Id, a.Id }, groups.Select(g => g.ProjectId).ToArray());
                Assert.Equal(new[] { 1, 1 }, groups.Select(g => g.Count).ToArray());

                // すべて確認済みにすると、どの案件の分も消える
                HomeNewMail.MarkAllSeen(db, T0.AddHours(6));
                Assert.Empty(HomeNewMail.Collect(db, store, T0.AddHours(6)));
            }
        }

        [Fact]
        public void The_button_says_the_project_and_the_number_of_mails()
        {
            Assert.Equal("ダミー親 ＞ ダミー子（3通）", HomeNewMail.ButtonText("ダミー親 ＞ ダミー子", 3));
        }

        private sealed class FakeSource : ITrackingMailSource
        {
            public List<InboundMail> Mails { get; } = new List<InboundMail>();
            public IReadOnlyList<MailFolderScope> TrackingFolders(string storeId) =>
                new List<MailFolderScope> { new MailFolderScope { StoreId = storeId, FolderId = "inbox", Name = "dummy-inbox" } };
            public MailScanPage Scan(MailFolderScope folder, DateTimeOffset since, DateTimeOffset until, int maxCount)
            {
                var mails = Mails.Where(m => m.FolderId == folder.FolderId && new DateTimeOffset(m.ReceivedAt) >= since && new DateTimeOffset(m.ReceivedAt) <= until).ToList();
                var page = new MailScanPage { Complete = mails.Count <= maxCount }; page.Mails.AddRange(mails.Take(maxCount)); return page;
            }
            public void SaveMessage(InboundMail mail, string path) => File.WriteAllText(path, "dummy-msg:" + mail.InternetMessageId);
            public void SaveFile(InboundMail mail, int index, string path) => File.WriteAllText(path, "dummy-file:" + mail.InternetMessageId);
            public string ReadText(InboundMail mail, int maxChars) => "ダミー本文 " + mail.InternetMessageId;
            public void Dispose() { }
        }
    }
}
