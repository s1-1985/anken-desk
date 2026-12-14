using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnkenDesk.Core;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>別の会話の候補（DECISIONS.md 04、schema 17）。ダミーデータのみ。</summary>
    public sealed class MailThreadCandidateTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);

        private static InboundMail Mail(string id, string conversation, string subject, string sender = "dummy@example.invalid", double hoursAgo = 1, bool sent = false)
            => new InboundMail
            {
                EntryId = "entry-" + id, StoreId = "dummy-store", FolderId = sent ? "sent" : "inbox", InternetMessageId = "<" + id + ">",
                Subject = subject, SenderAddress = sender, ConversationId = conversation, IsSent = sent,
                ReceivedAt = Now.AddHours(-hoursAgo).UtcDateTime, SentAt = Now.AddHours(-hoursAgo).UtcDateTime,
            };

        [Fact]
        public void Subjects_are_compared_without_reply_marks_spaces_or_width()
        {
            Assert.Equal("ダミー見積の件", MailThreadMatcher.NormalizeSubject("RE: Fw:  ダミー 見積の件"));
            Assert.Equal("ダミー見積の件", MailThreadMatcher.NormalizeSubject("ＲＥ：ダミー見積の件"));
            Assert.Equal("ダミー見積の件", MailThreadMatcher.NormalizeSubject("RE[2]: 返信: ダミー見積の件"));
            Assert.Equal("REPORT:ダミー", MailThreadMatcher.NormalizeSubject("Report: ダミー")); // 「RE」で始まる語は印ではない

            var known = new[] { "ダミー見積の件" };
            var parts = new[] { "DMY-1001", "AB1" };
            var people = new[] { "Person@Example.invalid" };
            Assert.Equal(new[] { "件名が同じ", "差出人が登録した会話の参加者" },
                MailThreadMatcher.Reasons(Mail("a", "t2", "RE: ダミー見積の件", "person@example.invalid"), known, parts, people));
            Assert.Equal(new[] { "件名が似ている" }, MailThreadMatcher.Reasons(Mail("b", "t3", "【至急】ダミー見積の件 追加分"), known, parts, people));
            Assert.Equal(new[] { "件名に品番「DMY-1001」" }, MailThreadMatcher.Reasons(Mail("c", "t4", "図面送付 dmy1001"), known, parts, people));
            Assert.Empty(MailThreadMatcher.Reasons(Mail("d", "t5", "別件のご相談", "person@example.invalid"), known, parts, people)); // 差出人だけでは候補にしない
            Assert.Empty(MailThreadMatcher.Reasons(Mail("e", "t6", "AB1の件"), known, parts, people)); // 短すぎる品番では判定しない
            Assert.Empty(MailThreadMatcher.Reasons(Mail("f", "t7", "見積"), known, parts, people)); // 短い件名は「似ている」にしない
            Assert.Equal(new[] { "件名が同じ" }, MailThreadMatcher.Reasons(Mail("g", "t8", "ダミー見積の件", "person@example.invalid", sent: true), known, parts, people)); // 送信は参加者の理由にしない
        }

        [Fact]
        public void Other_conversations_become_candidates_and_are_tracked_only_after_approval()
        {
            using (var f = new Fixture())
            {
                f.Source.Mails.Add(Mail("t2-1", "thread-2", "RE: ダミー見積の件", hoursAgo: 3));
                f.Source.Mails.Add(Mail("t3-1", "thread-3", "ダミー部品 DMY1001 の図面"));
                f.Source.Mails.Add(Mail("t4-1", "thread-4", "別件のご案内")); // 同じ差出人でも件名・品番が合わない
                f.Source.Mails.Add(Mail("t5-1", "thread-5", "ダミー見積の件", hoursAgo: 24 * 40)); // 追跡の開始日より前
                f.Source.Mails.Add(Mail("t6-1", "thread-6", "ダミー見積の件 その2", hoursAgo: 2));
                f.Db.AddMailWatch(f.Project.Id, f.Source.Mails.Last(), Now.AddDays(-30)); // 自分で登録済みの会話は候補にしない

                var first = f.Sync();
                Assert.Empty(first.Errors);
                Assert.Equal(2, first.NewCandidates);
                Assert.Contains("別の会話の候補 2件", MailCatchUp.Describe(first, Now)); // 起動時の追跡でも候補が出たことを知らせる
                Assert.Equal(2, f.Source.MsgWrites); // 候補のメールは保存しない（登録した2つの会話だけ）
                var candidates = f.Db.ListMailCandidates(f.Project.Id);
                Assert.Equal(new[] { "thread-3", "thread-2" }, candidates.Select(c => c.ConversationId)); // 新しいメールの順
                Assert.Contains("件名が同じ", candidates[1].Reasons);
                Assert.Contains("差出人が登録した会話の参加者", candidates[1].Reasons);
                Assert.Equal(f.Watch.Since, candidates[1].Since);
                Assert.Equal(2, f.Db.ListMailWatches().Count); // 候補になっただけでは追跡に加えない

                // もう一度追跡しても、同じ候補は増えない。新しいメールが来たら件名・日時を新しくする
                f.Source.Mails.Add(Mail("t2-2", "thread-2", "RE: RE: ダミー見積の件（追加）", hoursAgo: 0.5));
                Assert.Equal(0, f.Sync(Now.AddMinutes(10)).NewCandidates);
                var thread2 = f.Db.ListMailCandidates(f.Project.Id).Single(c => c.ConversationId == "thread-2");
                Assert.Equal("RE: RE: ダミー見積の件（追加）", thread2.Subject);

                // 外した会話は、同じ案件では二度と候補にしない。戻せる
                f.Db.RejectMailCandidate(f.Project.Id, "dummy-store", "thread-3", Now);
                f.Source.Mails.Add(Mail("t3-2", "thread-3", "RE: ダミー部品 DMY1001 の図面", hoursAgo: 0.2));
                Assert.Equal(0, f.Sync(Now.AddMinutes(20)).NewCandidates);
                Assert.Equal(new[] { "thread-2" }, f.Db.ListMailCandidates(f.Project.Id).Select(c => c.ConversationId));
                Assert.Equal(MailThreadCandidate.Rejected, f.Db.ListMailCandidates(f.Project.Id, true).Single(c => c.ConversationId == "thread-3").State);
                Assert.Throws<InvalidOperationException>(() => f.Db.AcceptMailCandidate(f.Project.Id, "dummy-store", "thread-3", Now));
                f.Db.RestoreMailCandidate(f.Project.Id, "dummy-store", "thread-3");
                Assert.Equal(2, f.Db.ListMailCandidates(f.Project.Id).Count);

                // 承認すると追跡に加わり、次の追跡でその会話のメールを保存する
                var writes = f.Source.MsgWrites;
                var watch = f.Db.AcceptMailCandidate(f.Project.Id, "dummy-store", "thread-2", Now);
                Assert.Equal("thread-2", watch.ConversationId);
                Assert.Equal(f.Watch.Since, watch.Since);
                Assert.Throws<InvalidOperationException>(() => f.Db.AcceptMailCandidate(f.Project.Id, "dummy-store", "thread-2", Now));
                Assert.Empty(f.Sync(Now.AddMinutes(30)).Errors);
                Assert.Equal(writes + 2, f.Source.MsgWrites); // thread-2の2通
                Assert.Equal(new[] { "thread-3" }, f.Db.ListMailCandidates(f.Project.Id).Select(c => c.ConversationId));
                Assert.Equal(MailThreadCandidate.Accepted, f.Db.ListMailCandidates(f.Project.Id, true).Single(c => c.ConversationId == "thread-2").State);
            }
        }

        [Fact]
        public void Candidates_belong_to_the_project_whose_conversation_matched()
        {
            using (var f = new Fixture())
            {
                var other = f.Db.AddSalesProject("ダミー別案件", "技術", "", Now);
                f.Source.Mails.Add(Mail("x-1", "thread-x", "ダミー別案件の打合せ"));
                f.Db.AddMailWatch(other.Id, f.Source.Mails.Last(), Now.AddDays(-30));
                f.Source.Mails.Add(Mail("t2-1", "thread-2", "RE: ダミー見積の件"));
                // 別の案件が追跡している会話も、件名が合えばこの案件の候補になる（どちらの案件かは本人が決める）
                f.Source.Mails.Add(Mail("x-2", "thread-x2", "ダミー見積の件 と ダミー別案件の打合せ"));

                Assert.Empty(f.Sync().Errors);
                Assert.Equal(new[] { "thread-2", "thread-x2" }, f.Db.ListMailCandidates(f.Project.Id).Select(c => c.ConversationId).OrderBy(x => x));
                Assert.Equal(new[] { "thread-x2" }, f.Db.ListMailCandidates(other.Id).Select(c => c.ConversationId));
                Assert.Equal(3, f.Db.ListMailCandidates(null).Count);
            }
        }

        [Fact]
        public void A_schema_16_database_and_backup_upgrade_with_no_candidates()
        {
            using (var t = new TempDir())
            {
                var dbPath = Path.Combine(t.Path, "a.db");
                using (var db = new AnkenDb(dbPath)) db.AddSalesProject("ダミー案件", "技術", "", Now);
                Execute(dbPath, "DROP TABLE mail_thread_candidate; PRAGMA user_version=16");
                using (var db = new AnkenDb(dbPath))
                {
                    Assert.Empty(db.ListMailCandidates(null));
                    Assert.NotNull(db.LastMigrationBackupPath);
                }
                Assert.Equal(17L, Scalar(dbPath, "PRAGMA user_version"));
            }
        }

        private sealed class Fixture : IDisposable
        {
            public TempDir Temp { get; } = new TempDir();
            public AnkenDb Db { get; }
            public LocalDocumentStore Documents { get; }
            public FakeSource Source { get; } = new FakeSource();
            public SalesProject Project { get; }
            public MailWatch Watch { get; }

            public Fixture()
            {
                Db = new AnkenDb(Path.Combine(Temp.Path, "a.db"));
                Documents = new LocalDocumentStore(Path.Combine(Temp.Path, "store"));
                Project = Db.AddSalesProject("ダミー営業案件", "見積依頼", "", Now);
                Db.AddProjectPart(Project.Id, "DMY-1001", "ダミー部品", Now);
                Source.Mails.Add(Mail("t1-1", "thread-1", "ダミー見積の件", hoursAgo: 5));
                Watch = Db.AddMailWatch(Project.Id, Source.Mails[0], Now.AddDays(-30));
            }

            public MailSyncResult Sync(DateTimeOffset? now = null)
                => MailTrackingEngine.Sync(Db, Documents, Source, Path.Combine(Temp.Path, "stage"), now ?? Now);

            public void Dispose() { Db.Dispose(); Temp.Dispose(); }
        }

        private sealed class FakeSource : ITrackingMailSource
        {
            public List<InboundMail> Mails { get; } = new List<InboundMail>();
            public int MsgWrites;

            public IReadOnlyList<MailFolderScope> TrackingFolders(string storeId)
                => new List<MailFolderScope> { new MailFolderScope { StoreId = storeId, FolderId = "inbox", Name = "dummy-inbox" } };

            public MailScanPage Scan(MailFolderScope folder, DateTimeOffset since, DateTimeOffset until, int maxCount)
            {
                var page = new MailScanPage();
                page.Mails.AddRange(Mails.Where(m => m.FolderId == folder.FolderId && new DateTimeOffset(m.ReceivedAt) >= since && new DateTimeOffset(m.ReceivedAt) <= until));
                return page;
            }

            public void SaveMessage(InboundMail mail, string path) { MsgWrites++; File.WriteAllText(path, "dummy-msg:" + mail.InternetMessageId); }
            public void SaveFile(InboundMail mail, int index, string path) => File.WriteAllText(path, "dummy-file");
            public string ReadText(InboundMail mail, int maxChars) => "ダミー本文";
            public void Dispose() { }
        }

        private static void Execute(string path, string sql)
        {
            using (var conn = new SqliteConnection("Data Source=" + path + ";Pooling=False"))
            {
                conn.Open();
                using (var cmd = conn.CreateCommand()) { cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
            }
        }

        private static object? Scalar(string path, string sql)
        {
            using (var conn = new SqliteConnection("Data Source=" + path + ";Pooling=False"))
            {
                conn.Open();
                using (var cmd = conn.CreateCommand()) { cmd.CommandText = sql; return cmd.ExecuteScalar(); }
            }
        }
    }
}
