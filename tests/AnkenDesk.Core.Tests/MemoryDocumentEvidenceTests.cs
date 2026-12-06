using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    public sealed class MemoryDocumentEvidenceTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 6, 19, 0, 0, TimeSpan.FromHours(9));
        private sealed class Fixture : IDisposable
        {
            public TempDir Temp { get; } = new TempDir();
            public AnkenDb Db { get; }
            public LocalDocumentStore Store { get; }
            public SalesProject Project { get; }
            public DocumentReceipt Receipt { get; }
            public ProjectMemoryEntry Memory { get; }
            public string Workspace { get; }
            public string DbPath { get; }
            public Fixture()
            {
                Workspace = Directory.CreateDirectory(Path.Combine(Temp.Path, "work")).FullName; DbPath = Path.Combine(Temp.Path, "app", "a.db");
                Db = new AnkenDb(DbPath); Db.SetSetting("workspace_root", Workspace); Store = new LocalDocumentStore(Path.Combine(Workspace, "_案件デスク資料"));
                Project = Db.AddSalesProject("ダミー資料根拠案件", "技術", "", Now);
                var input = Path.Combine(Temp.Path, "DUMMY-root.txt"); File.WriteAllText(input, "SOURCE-BODY-NOT-EXTRACTED");
                Receipt = Store.Receive(input, Guid.NewGuid(), Now); Store.Assign(Receipt.Id, Project, "技術", "ダミー関連", Now);
                Memory = Store.SaveProjectMemory(Project, new ProjectMemoryEntry { Id = Guid.NewGuid().ToString("N"), Title = "ダミー記憶",
                    Content = "保存済み本文", Reason = "初回", EvidenceNote = "ダミー確認メモ", OccurredOn = "20261206", SourceReceiptIds = new[] { Receipt.Id }.ToList() }, 0, true, Now).Entry;
            }
            public MemoryDocumentEvidence Resolve(long revision = 1) => Store.ResolveMemoryDocumentEvidence(Project.Id, Memory.Id, revision);
            public string PathFor(string? receiptId = null, string? hash = null, long revision = 1) => Store.ResolveMemoryDocumentOriginalPath(Project.Id, Memory.Id, revision,
                receiptId ?? Receipt.Id, hash ?? Receipt.Hash);
            public void Dispose() { Db.Dispose(); Temp.Dispose(); }
        }
        [Fact]
        public void Resolves_only_saved_sources_and_opens_archived_copy_instead_of_original_source_path()
        {
            using (var f = new Fixture())
            {
                var result = f.Resolve(); var source = Assert.Single(result.Documents);
                Assert.Equal(f.Receipt.Id, source.ReceiptId); Assert.Equal(f.Receipt.Hash, source.Hash); Assert.Equal("DUMMY-root.txt", source.OriginalName);
                Assert.Equal(f.Receipt.ReceivedAt, source.ReceivedAt); Assert.Equal(f.Receipt.Size, source.Size);
                Assert.Equal("技術", source.Category); Assert.True(source.CurrentlyLinked);
                var path = f.PathFor(); Assert.StartsWith(f.Store.Root, path); Assert.NotEqual(f.Receipt.SourcePath, path);
                File.Delete(f.Receipt.SourcePath); Assert.Equal(path, f.PathFor());
                Assert.Equal("SOURCE-BODY-NOT-EXTRACTED", File.ReadAllText(path));
            }
        }
        [Fact]
        public void Shared_original_bytes_keep_distinct_received_events_and_order()
        {
            using (var f = new Fixture())
            {
                var second = f.Store.Receive(f.Receipt.SourcePath, Guid.NewGuid(), Now.AddDays(1)); f.Store.Assign(second.Id, f.Project, "その他", "再受領", Now.AddDays(1));
                var input = f.Memory; input.SourceReceiptIds.Add(second.Id); input.Reason = "受領を追加";
                f.Store.SaveProjectMemory(f.Project, input, 1, true, Now.AddDays(1));
                var docs = f.Resolve(2).Documents; Assert.Equal(2, docs.Count); Assert.Equal(docs[0].Hash, docs[1].Hash);
                Assert.Equal(new[] { f.Receipt.Id, second.Id }, docs.Select(d => d.ReceiptId)); Assert.NotEqual(docs[0].ReceivedAt, docs[1].ReceivedAt);
            }
        }
        [Fact]
        public void Reclassification_and_unlinking_are_current_metadata_and_do_not_erase_historical_evidence()
        {
            using (var f = new Fixture())
            {
                f.Store.Assign(f.Receipt.Id, f.Project, "図面・仕様書", "分類訂正", Now);
                Assert.Equal("図面・仕様書", f.Resolve().Documents.Single().Category);
                f.Store.Unassign(f.Receipt.Id, f.Project, "現在の関連を解除", Now);
                var source = f.Resolve().Documents.Single(); Assert.False(source.CurrentlyLinked); Assert.Equal("", source.Category);
                Assert.Contains("過去の根拠", source.LinkStatus); Assert.True(File.Exists(f.PathFor()));
                Assert.Equal(1, f.Store.ListProjectMemory(f.Project.Id).Single().Revision);
            }
        }
        [Fact]
        public void Other_project_links_cannot_be_mistaken_for_current_project_links_or_memories()
        {
            using (var f = new Fixture())
            {
                var other = f.Db.AddSalesProject("別案件の秘密名", "", "", Now); f.Store.Unassign(f.Receipt.Id, f.Project, "解除", Now);
                f.Store.Assign(f.Receipt.Id, other, "見積", "別案件だけ関連", Now);
                Assert.False(f.Resolve().Documents.Single().CurrentlyLinked);
                Assert.Throws<InvalidOperationException>(() => f.Store.ResolveMemoryDocumentEvidence(other.Id, f.Memory.Id, 1));
            }
        }
        [Fact]
        public void Empty_source_list_preserves_verbal_evidence_note_without_guessing_a_file()
        {
            using (var f = new Fixture())
            {
                var input = f.Memory; input.SourceReceiptIds.Clear(); input.EvidenceNote = "口頭確認。DUMMY-root.txtという記載"; input.Reason = "口頭根拠へ訂正";
                f.Store.SaveProjectMemory(f.Project, input, 1, true, Now);
                var result = f.Resolve(2); Assert.Empty(result.Documents); Assert.Contains("口頭確認", result.Memory.EvidenceNote);
                Assert.Throws<InvalidOperationException>(() => f.PathFor(revision: 2));
            }
        }
        [Fact]
        public void Stale_memory_version_is_rejected_at_list_and_open_time()
        {
            using (var f = new Fixture())
            {
                f.Resolve(); var input = f.Memory; input.Reason = "本文改訂"; input.Content = "改訂本文"; f.Store.SaveProjectMemory(f.Project, input, 1, true, Now);
                Assert.Throws<InvalidOperationException>(() => f.Resolve()); Assert.Throws<InvalidOperationException>(() => f.PathFor());
                Assert.Equal("改訂本文", f.Resolve(2).Memory.Content);
            }
        }
        [Fact]
        public void Unselected_receipt_hash_mismatch_and_invalid_ids_cannot_open_a_file()
        {
            using (var f = new Fixture())
            {
                var second = f.Store.Receive(f.Receipt.SourcePath, Guid.NewGuid(), Now);
                Assert.Throws<InvalidOperationException>(() => f.PathFor(second.Id));
                Assert.Throws<InvalidOperationException>(() => f.PathFor(hash: new string('0', 64)));
                Assert.Throws<InvalidDataException>(() => f.PathFor("../other"));
                Assert.Throws<ArgumentException>(() => f.Resolve(0));
            }
        }
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Missing_or_changed_original_blocks_listing_and_opening(bool missing)
        {
            using (var f = new Fixture())
            {
                var path = f.PathFor(); if (missing) File.Delete(path); else File.WriteAllText(path, "改変原本");
                Assert.Throws<InvalidDataException>(() => f.Resolve()); Assert.Throws<InvalidDataException>(() => f.PathFor());
            }
        }
        [Fact]
        public void A_forged_memory_reference_to_a_receipt_never_linked_to_this_project_is_rejected()
        {
            using (var f = new Fixture())
            {
                var unlinked = f.Store.Receive(f.Receipt.SourcePath, Guid.NewGuid(), Now);
                var entry = f.Memory; entry.SourceReceiptIds = new[] { unlinked.Id }.ToList();
                var path = Directory.GetFiles(Path.Combine(f.Store.Root, "記憶記録", f.Project.Id.ToString("N"))).Single();
                using (var stream = File.Create(path)) new DataContractJsonSerializer(typeof(ProjectMemoryEntry)).WriteObject(stream, entry);
                Assert.Throws<InvalidDataException>(() => f.Resolve()); Assert.Throws<InvalidDataException>(() => f.PathFor(unlinked.Id));
            }
        }
        [Fact]
        public void Read_only_resolution_does_not_write_business_records_or_md()
        {
            using (var f = new Fixture())
            {
                var files = Directory.GetFiles(f.Store.Root, "*", SearchOption.AllDirectories).Where(p => Path.GetFileName(p) != "保管.lock").ToArray();
                var bytes = files.ToDictionary(p => p, File.ReadAllBytes); f.Resolve(); f.PathFor();
                foreach (var path in files) Assert.Equal(bytes[path], File.ReadAllBytes(path));
                Assert.Equal(files.OrderBy(p => p), Directory.GetFiles(f.Store.Root, "*", SearchOption.AllDirectories).Where(p => Path.GetFileName(p) != "保管.lock").OrderBy(p => p));
                Assert.Equal(f.Project.Revision, f.Db.GetSalesProject(f.Project.Id)!.Revision);
            }
        }
        [Fact]
        public void Restore_to_different_workspace_resolves_same_source_below_restored_root()
        {
            using (var f = new Fixture())
            {
                var backups = Path.Combine(f.Temp.Path, "backups"); var restores = Path.Combine(f.Temp.Path, "restores"); Directory.CreateDirectory(backups); Directory.CreateDirectory(restores);
                var package = WorkspaceBackup.Create(f.DbPath, f.Workspace, Path.Combine(f.Temp.Path, "stage"), backups, Now);
                var restored = WorkspaceBackup.Restore(package, restores, "copy"); var store = new LocalDocumentStore(Path.Combine(restored.Workspace, "_案件デスク資料"));
                var source = store.ResolveMemoryDocumentEvidence(f.Project.Id, f.Memory.Id, 1).Documents.Single();
                var path = store.ResolveMemoryDocumentOriginalPath(f.Project.Id, f.Memory.Id, 1, source.ReceiptId, source.Hash);
                Assert.StartsWith(store.Root, path); Assert.NotEqual(f.PathFor(), path); Assert.True(File.Exists(path));
            }
        }
    }
}
