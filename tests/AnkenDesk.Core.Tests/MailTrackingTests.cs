using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    public sealed class MailTrackingTests
    {
        // schema 12で足した表・列を外し、sales_projectをschema 10の形に作り直す（外部キー付きの列はDROP COLUMNできないため）。
        private const string V12TablesRemoved = "PRAGMA foreign_keys=OFF; DROP TABLE project_part; DROP TABLE project_kind; DROP INDEX idx_sales_project_parent; "
            + "CREATE TABLE sales_project_v10 (id TEXT PRIMARY KEY NOT NULL, name TEXT NOT NULL, kind TEXT NOT NULL, purpose TEXT NOT NULL, "
            + "is_closed INTEGER NOT NULL DEFAULT 0 CHECK (is_closed IN (0,1)), revision INTEGER NOT NULL DEFAULT 1, created_at TEXT NOT NULL, updated_at TEXT NOT NULL); "
            + "INSERT INTO sales_project_v10 SELECT id,name,kind,purpose,is_closed,revision,created_at,updated_at FROM sales_project; "
            + "DROP TABLE sales_project; ALTER TABLE sales_project_v10 RENAME TO sales_project; "
            + "DROP TABLE customer; ALTER TABLE client DROP COLUMN customer_id; ";

        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
        private static InboundMail Mail(string id = "<dummy-1>")
        {
            var mail = new InboundMail { EntryId = "entry-" + id, StoreId = "dummy-store", FolderId = "inbox", InternetMessageId = id,
                Subject = "ダミー確認", SenderAddress = "dummy@example.invalid", ConversationId = "thread-1",
                ReceivedAt = Now.AddHours(-1).UtcDateTime, SentAt = Now.AddHours(-1).UtcDateTime };
            mail.Attachments.Add(new InboundAttachment { Index = 1, FileName = "dummy.txt", Size = 8 }); return mail;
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
                Db = new AnkenDb(Path.Combine(Temp.Path, "a.db")); Documents = new LocalDocumentStore(Path.Combine(Temp.Path, "store"));
                Project = Db.AddSalesProject("ダミー営業案件", "技術", "", Now); Source.Mails.Add(Mail());
                Watch = Db.AddMailWatch(Project.Id, Source.Mails[0], Now.AddDays(-30));
            }
            public MailSyncResult Sync(DateTimeOffset? now = null, int limit = 5000) => MailTrackingEngine.Sync(Db, Documents, Source, Path.Combine(Temp.Path, "stage"), now ?? Now, limit);
            public void Dispose() { Db.Dispose(); Temp.Dispose(); }
        }
        private sealed class FakeSource : ITrackingMailSource
        {
            public List<InboundMail> Mails { get; } = new List<InboundMail>();
            public List<(DateTimeOffset Since, DateTimeOffset Until)> Scans { get; } = new List<(DateTimeOffset, DateTimeOffset)>();
            public bool Complete = true, FailAttachment, IncludeSent;
            public int MsgWrites, BodyReads, AttachmentWrites;
            public string Body = "ダミー本文 ローカル検索";
            public Action? DuringScan;
            public IReadOnlyList<MailFolderScope> TrackingFolders(string storeId)
            {
                var result = new List<MailFolderScope> { new MailFolderScope { StoreId = storeId, FolderId = "inbox", Name = "dummy-inbox" } };
                if (IncludeSent) result.Add(new MailFolderScope { StoreId = storeId, FolderId = "sent", Name = "dummy-sent", IsSent = true });
                return result;
            }
            public MailScanPage Scan(MailFolderScope folder, DateTimeOffset since, DateTimeOffset until, int maxCount)
            {
                Scans.Add((since, until)); DuringScan?.Invoke();
                var mails = Mails.Where(m => m.FolderId == folder.FolderId && new DateTimeOffset(m.ReceivedAt) >= since && new DateTimeOffset(m.ReceivedAt) <= until).ToList();
                var page = new MailScanPage { Complete = Complete && mails.Count <= maxCount }; page.Mails.AddRange(mails.Take(maxCount)); return page;
            }
            public void SaveMessage(InboundMail mail, string path) { MsgWrites++; File.WriteAllText(path, "dummy-msg:" + mail.InternetMessageId); }
            public void SaveFile(InboundMail mail, int index, string path) { AttachmentWrites++; if (FailAttachment) throw new IOException("dummy failure"); File.WriteAllText(path, "dummy-file"); }
            public string ReadText(InboundMail mail, int maxChars) { BodyReads++; return Body.Substring(0, Math.Min(Body.Length, maxChars)); }
            public void Dispose() { }
        }
        [Fact]
        public void Receipt_lookup_distinguishes_same_named_attachments_and_manual_receipts()
        {
            using (var f = new Fixture())
            {
                var other = Mail("<another>");
                f.Source.Mails.Add(other);
                Assert.Empty(f.Sync().Errors);
                foreach (var mail in f.Source.Mails)
                {
                    var key = TrackedMailIdentity.Key(mail);
                    foreach (var part in f.Db.ListTrackedMailParts(key))
                    {
                        var origin = f.Db.FindTrackedMailOrigin(part.ReceiptId)!;
                        Assert.Equal(key, origin.MailKey);
                        Assert.Equal(mail.Subject, origin.Subject);
                        Assert.Equal(part.PartKey == "msg" ? "メール原本" : part.PartKey == "body" ? "検索用本文" : "添付資料", origin.PartKind);
                        Assert.True(origin.ArchiveComplete);
                    }
                }
                Assert.Null(f.Db.FindTrackedMailOrigin(Guid.NewGuid().ToString("N")));
            }
        }

        [Fact]
        public void Partial_mail_is_identified_and_inconsistent_receipt_mapping_is_rejected()
        {
            using (var f = new Fixture())
            {
                f.Source.FailAttachment = true;
                Assert.NotEmpty(f.Sync().Errors);
                var key = TrackedMailIdentity.Key(f.Source.Mails[0]);
                var msg = TrackedMailIdentity.PartId(key, "msg").ToString("N");
                Assert.False(f.Db.FindTrackedMailOrigin(msg)!.ArchiveComplete);
                f.Db.RecordTrackedMailPart(key, "unexpected", msg, "dummy");
                Assert.Throws<InvalidDataException>(() => f.Db.FindTrackedMailOrigin(msg));
            }
        }

        [Fact]
        public void Strong_identity_survives_entry_move_and_never_merges_by_subject_or_date()
        {
            var a = Mail(); var b = Mail(); b.EntryId = "moved"; Assert.Equal(TrackedMailIdentity.Key(a), TrackedMailIdentity.Key(b));
            b.InternetMessageId = "<another>"; Assert.NotEqual(TrackedMailIdentity.Key(a), TrackedMailIdentity.Key(b));
            b = Mail(); b.StoreId = "other-store"; Assert.NotEqual(TrackedMailIdentity.Key(a), TrackedMailIdentity.Key(b));
            b = Mail(); b.SenderAddress = "other@example.invalid"; Assert.NotEqual(TrackedMailIdentity.Key(a), TrackedMailIdentity.Key(b));
        }
        [Fact]
        public void Weak_identity_uses_store_and_entry_only_and_rejects_missing_identity()
        {
            var a = Mail(""); var b = Mail(""); b.EntryId = "other";
            Assert.NotEqual(TrackedMailIdentity.Key(a), TrackedMailIdentity.Key(b));
            a.EntryId = ""; Assert.Throws<ArgumentException>(() => TrackedMailIdentity.Key(a));
            a.StoreId = ""; Assert.Throws<ArgumentException>(() => TrackedMailIdentity.Key(a));
        }
        [Fact]
        public void Sync_saves_thread_msg_body_and_attachments_reuses_parts_and_keeps_business_state()
        {
            using (var f = new Fixture())
            {
                var client = f.Db.AddClient("ダミー客先");
                var quote = f.Db.InsertAnken(new AnkenInput { ClientId = client.Id, PartNumber = "DUMMY", RequestDate = Now.Date, ReplyDueDate = Now.Date.AddDays(3) }, "dummy");
                var supplier = f.Db.AddSupplier("ダミー調達先", "D", "", ""); f.Db.AddSupplierToAnken(quote.Id, supplier.Id);
                var unrelated = Mail("<other-thread>"); unrelated.ConversationId = "thread-2"; f.Source.Mails.Add(unrelated);
                Assert.Empty(f.Sync().Errors); Assert.Equal(3, f.Documents.ListReceipts().Count); Assert.Equal(3, f.Documents.ListAssignments().Count);
                Assert.Null(f.Db.ListAnkenSuppliers(quote.Id).Single().ReceivedAt);
                Assert.Equal(Now, f.Db.GetMailScanCursor(f.Watch.Id, "inbox"));
                Assert.Empty(f.Sync().Errors);
                Assert.Equal(1, f.Sync(Now.AddHours(1)).AlreadySaved);
                Assert.Equal(1, f.Source.MsgWrites); Assert.Equal(1, f.Source.BodyReads); Assert.Equal(1, f.Source.AttachmentWrites);
                Assert.Equal(3, f.Documents.ListReceipts().Count); Assert.Single(f.Documents.SearchText("ローカル検索").Hits);
                Assert.Equal(Now.AddDays(-2), f.Source.Scans.Last().Since);
            }
        }
        [Fact]
        public void Attachment_failure_keeps_cursor_and_retry_uses_already_saved_parts()
        {
            using (var f = new Fixture())
            {
                f.Source.FailAttachment = true; Assert.NotEmpty(f.Sync().Errors);
                Assert.Null(f.Db.GetMailScanCursor(f.Watch.Id, "inbox")); Assert.Equal(2, f.Documents.ListReceipts().Count);
                f.Source.FailAttachment = false; Assert.Empty(f.Sync().Errors);
                Assert.Equal(3, f.Documents.ListReceipts().Count); Assert.Equal(1, f.Source.MsgWrites); Assert.Equal(1, f.Source.BodyReads);
                Assert.Equal(2, f.Source.AttachmentWrites); Assert.Equal(Now, f.Db.GetMailScanCursor(f.Watch.Id, "inbox"));
            }
        }
        [Fact]
        public void Incomplete_scan_saves_visible_parts_without_advancing_cursor()
        {
            using (var f = new Fixture())
            {
                f.Source.Complete = false; var result = f.Sync(); Assert.NotEmpty(result.Errors);
                Assert.Equal(1, result.Imported); Assert.Null(f.Db.GetMailScanCursor(f.Watch.Id, "inbox"));
                f.Source.Complete = true; Assert.Empty(f.Sync().Errors); Assert.Equal(1, f.Source.MsgWrites);
            }
        }
        [Fact]
        public void Capped_scan_does_not_skip_older_mail_on_retry()
        {
            using (var f = new Fixture())
            {
                f.Source.Mails.Add(Mail("<dummy-2>")); Assert.NotEmpty(f.Sync(limit: 1).Errors); Assert.Null(f.Db.GetMailScanCursor(f.Watch.Id, "inbox"));
                Assert.Empty(f.Sync(limit: 2).Errors); Assert.Equal(6, f.Documents.ListReceipts().Count); Assert.Equal(2, f.Source.MsgWrites);
            }
        }
        [Fact]
        public void Read_error_or_changed_fingerprint_does_not_advance_or_overwrite()
        {
            using (var f = new Fixture())
            {
                var mail = f.Source.Mails[0]; mail.ReadErrors.Add("dummy metadata failure"); Assert.NotEmpty(f.Sync().Errors); Assert.Empty(f.Documents.ListReceipts());
                mail.ReadErrors.Clear(); Assert.Empty(f.Sync().Errors);
                mail.Subject = "変更された件名"; Assert.NotEmpty(f.Sync(Now.AddHours(1)).Errors);
                Assert.Equal(Now, f.Db.GetMailScanCursor(f.Watch.Id, "inbox")); Assert.Equal(1, f.Source.MsgWrites);
            }
        }
        [Fact]
        public void Two_projects_share_raw_mail_and_manual_classification_or_unlink_survives_resync()
        {
            using (var f = new Fixture())
            {
                var second = f.Db.AddSalesProject("ダミー第二案件", "品質", "", Now); f.Db.AddMailWatch(second.Id, f.Source.Mails[0], f.Watch.Since);
                Assert.Empty(f.Sync().Errors); Assert.Equal(3, f.Documents.ListReceipts().Count); Assert.Equal(6, f.Documents.ListAssignments().Count); Assert.Equal(1, f.Source.MsgWrites);
                var receipts = f.Documents.ListReceipts(); f.Documents.Assign(receipts[0].Id, f.Project, "その他", "本人の訂正", Now);
                f.Documents.Unassign(receipts[1].Id, f.Project, "本人の解除", Now);
                Assert.Empty(f.Sync(Now.AddHours(1)).Errors); var assignments = f.Documents.ListAssignments();
                Assert.Equal(5, assignments.Count); Assert.Equal("その他", assignments.Single(a => a.ProjectId == f.Project.Id.ToString("N") && a.ReceiptId == receipts[0].Id).Category);
                Assert.DoesNotContain(assignments, a => a.ProjectId == f.Project.Id.ToString("N") && a.ReceiptId == receipts[1].Id);
            }
        }
        [Fact]
        public void Disabled_watch_skips_scan_and_reset_guards_against_inflight_cursor_update()
        {
            using (var f = new Fixture())
            {
                f.Db.SetMailWatchEnabled(f.Watch.Id, false); Assert.Empty(f.Sync().Errors); Assert.Empty(f.Source.Scans);
                f.Db.SetMailWatchEnabled(f.Watch.Id, true);
                f.Source.DuringScan = () => f.Db.ResetMailWatchSince(f.Watch.Id, Now.AddDays(-90));
                Assert.NotEmpty(f.Sync().Errors); Assert.Null(f.Db.GetMailScanCursor(f.Watch.Id, "inbox"));
                f.Source.DuringScan = null; Assert.Empty(f.Sync().Errors);
                f.Db.ResetMailWatchSince(f.Watch.Id, Now.AddDays(-90)); Assert.Null(f.Db.GetMailScanCursor(f.Watch.Id, "inbox"));
            }
        }
        [Fact]
        public void Duplicate_anchor_keeps_cursor_start_and_pause_state()
        {
            using (var f = new Fixture())
            {
                Assert.Empty(f.Sync().Errors); f.Db.SetMailWatchEnabled(f.Watch.Id, false);
                var existing = f.Db.AddMailWatch(f.Project.Id, f.Source.Mails[0], Now.AddDays(-99));
                Assert.Equal(f.Watch.Id, existing.Id); Assert.Equal(f.Watch.Since, existing.Since); Assert.False(existing.Enabled);
                Assert.Equal(Now, f.Db.GetMailScanCursor(existing.Id, "inbox"));
            }
        }
        [Fact]
        public void Sent_folder_is_saved_and_checkpointed_separately()
        {
            using (var f = new Fixture())
            {
                f.Source.IncludeSent = true; var sent = Mail("<sent>"); sent.FolderId = "sent"; sent.IsSent = true; f.Source.Mails.Add(sent);
                Assert.Empty(f.Sync().Errors); Assert.Equal(6, f.Documents.ListReceipts().Count);
                Assert.Equal(Now, f.Db.GetMailScanCursor(f.Watch.Id, "sent")); Assert.Contains(f.Documents.ListReceipts(), r => r.DateBasis == "メール送信日");
            }
        }
        [Fact]
        public void Truncated_body_is_labeled_and_msg_remains_preserved()
        {
            using (var f = new Fixture())
            {
                f.Source.Body = new string('x', MailTrackingEngine.BodyLimit + 100); Assert.Empty(f.Sync().Errors);
                var body = f.Documents.ListReceipts().Single(r => r.OriginalName.EndsWith("_本文.txt"));
                Assert.Contains("先頭128000文字で省略", File.ReadAllText(f.Documents.OriginalPath(body.Id)));
                Assert.Equal(1, f.Source.MsgWrites);
            }
        }
        [Fact]
        public void Missing_or_corrupt_saved_receipt_holds_cursor_instead_of_claiming_complete()
        {
            using (var f = new Fixture())
            {
                Assert.Empty(f.Sync().Errors); var receipt = f.Documents.ListReceipts()[0];
                File.WriteAllText(f.Documents.OriginalPath(receipt.Id), "tampered");
                Assert.NotEmpty(f.Sync(Now.AddHours(1)).Errors); Assert.Equal(Now, f.Db.GetMailScanCursor(f.Watch.Id, "inbox"));
                Assert.Equal(1, f.Source.MsgWrites);
            }
        }
        [Fact]
        public void Receipt_saved_before_database_part_index_is_recovered_without_reexport()
        {
            using (var f = new Fixture())
            {
                Assert.Empty(f.Sync().Errors);
                using (var conn = new SqliteConnection("Data Source=" + Path.Combine(f.Temp.Path, "a.db")))
                { conn.Open(); using (var cmd = conn.CreateCommand()) { cmd.CommandText = "DELETE FROM tracked_mail_part; UPDATE tracked_mail SET complete=0"; cmd.ExecuteNonQuery(); } }
                Assert.Empty(f.Sync(Now.AddHours(1)).Errors); Assert.Equal(3, f.Documents.ListReceipts().Count);
                Assert.Equal(3, f.Db.ListTrackedMailParts(TrackedMailIdentity.Key(f.Source.Mails[0])).Count);
                Assert.Equal(1, f.Source.MsgWrites); Assert.Equal(1, f.Source.BodyReads); Assert.Equal(1, f.Source.AttachmentWrites);
            }
        }
        [Fact]
        public void Start_in_another_timezone_is_inclusive_and_does_not_include_future_mail()
        {
            using (var f = new Fixture())
            {
                var start = Now.AddHours(-1).ToOffset(TimeSpan.FromHours(9)); f.Db.ResetMailWatchSince(f.Watch.Id, start);
                var before = Mail("<before>"); before.ReceivedAt = start.AddTicks(-1).UtcDateTime; f.Source.Mails.Add(before);
                var future = Mail("<future>"); future.ReceivedAt = Now.AddTicks(1).UtcDateTime; f.Source.Mails.Add(future);
                Assert.Empty(f.Sync().Errors); Assert.Equal(3, f.Documents.ListReceipts().Count);
                Assert.Equal(start, f.Source.Scans.Single().Since);
                f.Db.ResetMailWatchSince(f.Watch.Id, Now.AddDays(1)); Assert.NotEmpty(f.Sync().Errors);
                Assert.Null(f.Db.GetMailScanCursor(f.Watch.Id, "inbox"));
            }
        }
        [Fact]
        public void Missing_message_id_is_reported_and_identical_attachment_names_are_kept_by_index()
        {
            using (var f = new Fixture())
            {
                var mail = f.Source.Mails[0]; mail.InternetMessageId = "";
                mail.Attachments.Add(new InboundAttachment { Index = 2, FileName = "dummy.txt", Size = 8 });
                var result = f.Sync(); Assert.Empty(result.Errors); Assert.Equal(1, result.WeakIdentity);
                Assert.Equal(4, f.Documents.ListReceipts().Count); Assert.Equal(2, f.Source.AttachmentWrites);
                Assert.Empty(f.Sync(Now.AddHours(1)).Errors); Assert.Equal(4, f.Documents.ListReceipts().Count);
            }
        }
        [Fact]
        public void V10_migration_preserves_project_quote_and_snapshots_prior_schema()
        {
            using (var t = new TempDir())
            {
                var path = Path.Combine(t.Path, "a.db"); Guid projectId; long quoteId;
                using (var db = new AnkenDb(path))
                {
                    var client = db.AddClient("ダミー客先"); quoteId = db.InsertAnken(new AnkenInput { ClientId = client.Id, PartNumber = "DUMMY", RequestDate = Now.Date, ReplyDueDate = Now.Date }, "dummy").Id;
                    projectId = db.AddSalesProject("ダミー親案件", "技術", "", Now).Id; db.LinkQuoteToProject(projectId, quoteId, Now);
                }
                using (var conn = new SqliteConnection("Data Source=" + path))
                { conn.Open(); using (var cmd = conn.CreateCommand()) { cmd.CommandText = "DROP TABLE mail_scan_cursor; DROP TABLE tracked_mail_part; DROP TABLE tracked_mail; DROP TABLE mail_watch; " + V12TablesRemoved + "PRAGMA user_version=10"; cmd.ExecuteNonQuery(); } }
                using (var db = new AnkenDb(path))
                {
                    Assert.Equal(1, db.GetSalesProject(projectId)!.QuoteCount); Assert.Equal(quoteId, db.ListAnkens().Single().Id); Assert.Empty(db.ListMailWatches());
                    using (var old = new SqliteConnection("Data Source=" + db.LastMigrationBackupPath))
                    { old.Open(); using (var cmd = old.CreateCommand()) { cmd.CommandText = "PRAGMA user_version"; Assert.Equal(10L, cmd.ExecuteScalar()); } }
                }
            }
        }
    }
}
