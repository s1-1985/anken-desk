using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>コピーの途中で止まった取り込みの続きと、保管庫の鍵の待ち合わせ（PR #82へのレビュー指摘）。</summary>
    [Collection("DocumentStoreLockWait")]
    public sealed class DocumentStoreResumeTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 14, 17, 0, 0, TimeSpan.FromHours(9));

        private static string Source(TempDir t, string name, string text)
        { var path = Path.Combine(t.Path, name); File.WriteAllText(path, text); return path; }

        private static string Intent(string id, string source)
            => "{\"Id\":\"" + id + "\",\"OriginalName\":\"" + Path.GetFileName(source) + "\",\"ReceivedAt\":\"2026-12-14T17:00:00.0000000+09:00\",\"SourcePath\":\""
               + Path.GetFullPath(source).Replace("\\", "\\\\") + "\"}";

        [Fact]
        public void A_copy_stopped_midway_is_redone_when_the_same_file_is_received_again()
        {
            using (var t = new TempDir())
            {
                var root = Path.Combine(t.Path, "store");
                var store = new LocalDocumentStore(root);
                var source = Source(t, "DUMMY-mail.msg", "ダミーのメール本文。最後まで");
                var id = Guid.NewGuid();
                var stage = Path.Combine(root, "保全中", id.ToString("N"));
                Directory.CreateDirectory(stage);
                File.WriteAllText(Path.Combine(stage, "intent.json"), Intent(id.ToString("N"), source), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(stage, "data.part"), "ダミーのメール"); // 途中まで

                var receipt = store.Receive(source, id, Now);

                Assert.Equal("ダミーのメール本文。最後まで", File.ReadAllText(store.OriginalPath(receipt.Id)));
                Assert.False(Directory.Exists(stage));
                Assert.Single(store.ListReceipts());
                Assert.Empty(store.Recover().Issues);
            }
        }

        [Fact]
        public void A_stopped_copy_with_no_intent_yet_is_also_redone()
        {
            using (var t = new TempDir())
            {
                var root = Path.Combine(t.Path, "store");
                var store = new LocalDocumentStore(root);
                var source = Source(t, "DUMMY-a.txt", "ダミーA");
                var id = Guid.NewGuid();
                var stage = Path.Combine(root, "保全中", id.ToString("N"));
                Directory.CreateDirectory(stage); // フォルダを作った直後に止まった

                Assert.Equal("ダミーA", File.ReadAllText(store.OriginalPath(store.Receive(source, id, Now).Id)));
                Assert.False(Directory.Exists(stage));
            }
        }

        [Fact]
        public void A_stopped_copy_is_kept_when_it_came_from_another_file_or_holds_unknown_files()
        {
            using (var t = new TempDir())
            {
                var root = Path.Combine(t.Path, "store");
                var store = new LocalDocumentStore(root);
                var source = Source(t, "DUMMY-b.txt", "ダミーB");
                var other = Source(t, "DUMMY-other.txt", "別のダミー");

                var id = Guid.NewGuid();
                var stage = Path.Combine(root, "保全中", id.ToString("N"));
                Directory.CreateDirectory(stage);
                File.WriteAllText(Path.Combine(stage, "intent.json"), Intent(id.ToString("N"), other), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(stage, "data.part"), "別の");
                Assert.Throws<InvalidOperationException>(() => store.Receive(source, id, Now));
                Assert.Equal("別の", File.ReadAllText(Path.Combine(stage, "data.part")));

                var id2 = Guid.NewGuid();
                var stage2 = Path.Combine(root, "保全中", id2.ToString("N"));
                Directory.CreateDirectory(stage2);
                File.WriteAllText(Path.Combine(stage2, "本人のメモ.txt"), "消さない");
                Assert.Throws<InvalidOperationException>(() => store.Receive(source, id2, Now));
                Assert.Equal("消さない", File.ReadAllText(Path.Combine(stage2, "本人のメモ.txt")));
                Assert.Empty(store.ListReceipts());
            }
        }

        [Fact]
        public void Store_operations_wait_while_another_process_holds_the_store_and_then_report_it()
        {
            var saved = LocalDocumentStore.LockWait;
            try
            {
                using (var t = new TempDir())
                {
                    var root = Path.Combine(t.Path, "store");
                    var store = new LocalDocumentStore(root);
                    var lockPath = Path.Combine(root, "保管.lock");

                    // 少しの間だけ使用中なら、待ってから続ける。
                    LocalDocumentStore.LockWait = TimeSpan.FromSeconds(10);
                    using (var started = new ManualResetEventSlim())
                    {
                        var holder = new Thread(() =>
                        {
                            using (new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                            { started.Set(); Thread.Sleep(400); }
                        });
                        holder.Start();
                        started.Wait();
                        Assert.Empty(store.ListReceipts());
                        holder.Join();
                    }

                    // 待っても空かなければ、使用中と伝える。
                    LocalDocumentStore.LockWait = TimeSpan.FromMilliseconds(300);
                    using (new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                    {
                        var error = Assert.Throws<IOException>(() => store.ListReceipts());
                        Assert.Contains("使用中", error.Message);
                    }
                    Assert.Empty(store.ListReceipts());
                }
            }
            finally { LocalDocumentStore.LockWait = saved; }
        }
    }
}
