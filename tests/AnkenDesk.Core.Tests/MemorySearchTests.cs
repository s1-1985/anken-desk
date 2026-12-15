using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>案件をまたいだ記憶の検索（DECISIONS 07）。</summary>
    public sealed class MemorySearchTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.FromHours(9));
        private static readonly DateTime Today = new DateTime(2026, 12, 15);

        private sealed class Fixture : IDisposable
        {
            public TempDir Temp { get; } = new TempDir();
            public AnkenDb Db { get; }
            public LocalDocumentStore Store { get; }
            public SalesProject A { get; }
            public SalesProject B { get; }
            private readonly Dictionary<Guid, string> _receipts = new Dictionary<Guid, string>();
            public Fixture()
            {
                var workspace = Directory.CreateDirectory(Path.Combine(Temp.Path, "work")).FullName;
                Db = new AnkenDb(Path.Combine(Temp.Path, "app", "anken.db")); Db.SetSetting("workspace_root", workspace);
                Store = new LocalDocumentStore(Path.Combine(workspace, "_案件デスク資料"));
                A = Db.AddSalesProject("ダミー案件A", "技術", "", Now); B = Db.AddSalesProject("ダミー案件B", "価格", "", Now);
                foreach (var p in new[] { A, B })
                {
                    var path = Path.Combine(Temp.Path, "DUMMY_根拠_" + p.Name + ".txt"); File.WriteAllText(path, "dummy source " + p.Name);
                    var receipt = Store.Receive(path, Guid.NewGuid(), Now); Store.Assign(receipt.Id, p, "技術", "ダミー根拠", Now);
                    _receipts[p.Id] = receipt.Id;
                }
            }
            public ProjectMemoryEntry Save(SalesProject project, string title, string content, string state = "確定", string occurred = "20261210", string validUntil = "")
            {
                var input = new ProjectMemoryEntry { Id = Guid.NewGuid().ToString("N"), ProjectId = project.Id.ToString("N"), Title = title, Content = content,
                    Kind = "教訓", State = state, Reason = "ダミー理由", OccurredOn = occurred, ValidUntil = validUntil, SourceReceiptIds = new List<string> { _receipts[project.Id] } };
                return Store.SaveProjectMemory(project, input, 0, true, Now).Entry;
            }
            public void Dispose() { Db.Dispose(); Temp.Dispose(); }
        }

        [Fact]
        public void Finds_memories_of_every_project_when_all_terms_match()
        {
            using (var f = new Fixture())
            {
                f.Save(f.A, "ダミー板厚の教訓", "板厚を変えると金型の修正が要る", occurred: "20261201");
                f.Save(f.B, "ダミー価格交渉", "板厚の公差を広げて単価を下げた", occurred: "20261212");
                f.Save(f.B, "無関係", "ほかの話");
                var result = f.Store.SearchProjectMemory("板厚", false, Today);
                Assert.Equal(new[] { f.B.Id, f.A.Id }, result.Hits.Select(h => h.ProjectId).ToArray());
                Assert.All(result.Hits, h => Assert.Equal("● 確定", h.StateLabel));
                var both = f.Store.SearchProjectMemory("板厚　金型", false, Today);
                Assert.Equal(f.A.Id, both.Hits.Single().ProjectId);
                Assert.Empty(f.Store.SearchProjectMemory("   ", false, Today).Hits);
                Assert.Empty(result.Problems);
            }
        }

        [Fact]
        public void Withdrawn_expired_memories_are_excluded_unless_asked_and_marked_with_text()
        {
            using (var f = new Fixture())
            {
                f.Save(f.A, "ダミー有効", "共通の語");
                f.Save(f.A, "ダミー撤回", "共通の語", state: "撤回");
                f.Save(f.B, "ダミー期限切れ", "共通の語", state: "暫定", validUntil: "20261214");
                Assert.Equal("ダミー有効", f.Store.SearchProjectMemory("共通の語", false, Today).Hits.Single().Entry.Title);
                var all = f.Store.SearchProjectMemory("共通の語", true, Today).Hits;
                Assert.Equal(3, all.Count);
                Assert.False(all[0].Inactive);
                Assert.Contains(all, h => h.StateLabel == "× 撤回" && h.Inactive);
                Assert.Contains(all, h => h.StateLabel == "▲ 期限切れ（暫定）" && h.Inactive);
            }
        }

        [Fact]
        public void Only_the_latest_revision_is_searched()
        {
            using (var f = new Fixture())
            {
                var first = f.Save(f.A, "ダミー件名", "古い語");
                var revised = new ProjectMemoryEntry { Id = first.Id, ProjectId = first.ProjectId, Title = first.Title, Content = "新しい語", Kind = first.Kind,
                    State = first.State, Reason = "直した", OccurredOn = first.OccurredOn, SourceReceiptIds = first.SourceReceiptIds.ToList() };
                f.Store.SaveProjectMemory(f.A, revised, 1, true, Now);
                Assert.Empty(f.Store.SearchProjectMemory("古い語", true, Today).Hits);
                Assert.Equal(2, f.Store.SearchProjectMemory("新しい語", true, Today).Hits.Single().Entry.Revision);
            }
        }

        [Fact]
        public void A_broken_project_memory_is_reported_and_other_projects_are_still_searched()
        {
            using (var f = new Fixture())
            {
                f.Save(f.A, "ダミー件名", "探す語");
                f.Save(f.B, "ダミー件名", "探す語");
                var broken = Path.Combine(f.Store.Root, "記憶記録", f.B.Id.ToString("N"));
                File.WriteAllText(Path.Combine(broken, "zz.txt"), "unknown");
                var result = f.Store.SearchProjectMemory("探す語", false, Today);
                Assert.Equal(f.A.Id, result.Hits.Single().ProjectId);
                Assert.Single(result.Problems);
                Assert.StartsWith(f.B.Id.ToString("N"), result.Problems[0]);
            }
        }
    }
}
