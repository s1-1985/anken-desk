using System;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    public sealed class DocumentTextSearchTests
    {
        private static DocumentReceipt Add(TempDir t, LocalDocumentStore store, string name, string content, Encoding? encoding = null)
        { var path = Path.Combine(t.Path, name); File.WriteAllText(path, content, encoding ?? new UTF8Encoding(false)); return store.Receive(path, Guid.NewGuid(), DateTimeOffset.UtcNow); }
        [Fact]
        public void Search_matches_all_terms_across_filename_and_body_without_external_services()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Path.Combine(t.Path, "store"));
                var receipt = Add(t, store, "DUMMY.txt", "試作日程を確認する。MEETING は来週。"); Add(t, store, "OTHER.txt", "試作のみ");
                var result = store.SearchText("dummy　試作 meeting"); Assert.Equal(receipt.Id, Assert.Single(result.Hits).ReceiptId);
                Assert.Contains("試作日程", result.Hits[0].Snippet); Assert.Empty(result.Errors);
                Assert.Equal("試作日程を確認する。MEETING は来週。", File.ReadAllText(Path.Combine(t.Path, "DUMMY.txt")));
                Assert.Empty(store.SearchText("存在しない単語").Hits);
            }
        }
        [Fact]
        public void Utf16_bom_is_supported_and_binary_or_invalid_utf8_is_reported()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Path.Combine(t.Path, "store"));
                Add(t, store, "utf16.txt", "日本語の本文", Encoding.Unicode); Add(t, store, "binary.txt", "zero\0bytes");
                var path = Path.Combine(t.Path, "invalid.txt"); File.WriteAllBytes(path, new byte[] { 0x81, 0xff }); store.Receive(path, Guid.NewGuid(), DateTimeOffset.UtcNow);
                var result = store.SearchText("日本語"); Assert.Single(result.Hits); Assert.Equal(2, result.Errors.Count);
            }
        }
        [Fact]
        public void Office_files_and_oversize_text_search_filename_only_and_report_limits()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Path.Combine(t.Path, "store")); Add(t, store, "DUMMY.pdf", "hiddenneedle");
                Add(t, store, "DUMMY.txt", new string('x', 1048577) + "hiddenneedle");
                var result = store.SearchText("dummy"); Assert.Equal(2, result.Hits.Count); Assert.Equal(2, result.FilenameOnly); Assert.Equal(1, result.Limited);
                Assert.Empty(store.SearchText("hiddenneedle").Hits);
            }
        }
        [Fact]
        public void Character_and_hit_caps_are_explicit_and_integrity_failure_is_reported()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Path.Combine(t.Path, "store"));
                var a = Add(t, store, "a.txt", "match then laterneedle"); Add(t, store, "b.txt", "match other");
                var limited = store.SearchText("laterneedle", maxChars: 5); Assert.Empty(limited.Hits); Assert.Equal(2, limited.Limited);
                var hits = store.SearchText("match", maxHits: 1); Assert.Single(hits.Hits); Assert.True(hits.HitLimitReached);
                File.WriteAllText(store.OriginalPath(a.Id), "tampered"); var failed = store.SearchText("match"); Assert.Single(failed.Errors); Assert.Single(failed.Hits);
            }
        }
        [Fact]
        public void Text_extension_on_a_later_receipt_is_searchable_even_when_original_was_named_pdf()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Path.Combine(t.Path, "store"));
                Add(t, store, "first.pdf", "deduplicatedneedle"); var second = Add(t, store, "later.txt", "deduplicatedneedle");
                var result = store.SearchText("deduplicatedneedle"); Assert.Equal(second.Id, Assert.Single(result.Hits).ReceiptId);
            }
        }
        [Theory]
        [InlineData("")]
        [InlineData(" 　\t\n")]
        public void Empty_query_is_rejected(string query)
        {
            using (var t = new TempDir()) Assert.Throws<ArgumentException>(() => new LocalDocumentStore(Path.Combine(t.Path, "store")).SearchText(query));
        }
    }
}
