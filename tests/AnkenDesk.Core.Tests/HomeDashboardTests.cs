using System;
using System.IO;
using System.Linq;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>ホームに固定する営業案件と、未分類の資料の件数（DECISIONS.md 28）。ダミーデータのみ。</summary>
    public class HomeDashboardTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.FromHours(9));

        [Fact]
        public void Pinning_keeps_the_order_ignores_repeats_and_unpinning_keeps_the_rest()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var a = db.AddSalesProject("ダミーA", "見積依頼", "", Now);
                var b = db.AddSalesProject("ダミーB", "価格", "", Now);
                var c = db.AddSalesProject("ダミーC", "納期", "", Now);
                Assert.Empty(db.ListPinnedProjects());

                db.SetProjectPinned(c.Id, true);
                db.SetProjectPinned(a.Id, true);
                db.SetProjectPinned(c.Id, true); // 同じ状態なら何もしない
                db.SetProjectPinned(b.Id, true);
                Assert.Equal(new[] { "ダミーC", "ダミーA", "ダミーB" }, db.ListPinnedProjects().Select(p => p.Name).ToArray());
                Assert.True(db.IsProjectPinned(a.Id));

                db.SetProjectPinned(a.Id, false);
                db.SetProjectPinned(a.Id, false);
                Assert.Equal(new[] { "ダミーC", "ダミーB" }, db.ListPinnedProjects().Select(p => p.Name).ToArray());
                Assert.False(db.IsProjectPinned(a.Id));
            }
        }

        [Fact]
        public void Pinning_rejects_unknown_projects_and_more_than_the_limit_without_changing_the_setting()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                Assert.Throws<InvalidOperationException>(() => db.SetProjectPinned(Guid.NewGuid(), true));
                var ids = Enumerable.Range(0, AnkenDb.MaxPinnedProjects + 1)
                    .Select(i => db.AddSalesProject("ダミー" + i, "見積依頼", "", Now).Id).ToList();
                foreach (var id in ids.Take(AnkenDb.MaxPinnedProjects)) db.SetProjectPinned(id, true);
                var before = db.GetSetting(AnkenDb.PinnedProjectsSettingKey);
                Assert.Throws<InvalidOperationException>(() => db.SetProjectPinned(ids.Last(), true));
                Assert.Equal(before, db.GetSetting(AnkenDb.PinnedProjectsSettingKey));
                Assert.Equal(AnkenDb.MaxPinnedProjects, db.ListPinnedProjects().Count);
            }
        }

        [Fact]
        public void Broken_or_stale_pin_values_are_skipped_and_cleaned_on_the_next_change()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var a = db.AddSalesProject("ダミーA", "見積依頼", "", Now);
                var b = db.AddSalesProject("ダミーB", "見積依頼", "", Now);
                var gone = Guid.NewGuid().ToString("N");
                db.SetSetting(AnkenDb.PinnedProjectsSettingKey, "壊れた値," + gone + "," + a.Id.ToString("N") + "," + a.Id.ToString("N"));
                Assert.Equal(new[] { a.Id }, db.ListPinnedProjects().Select(p => p.Id).ToArray());

                db.SetProjectPinned(b.Id, true);
                Assert.Equal(a.Id.ToString("N") + "," + b.Id.ToString("N"), db.GetSetting(AnkenDb.PinnedProjectsSettingKey));
            }
        }

        [Fact]
        public void Unassigned_count_matches_receipts_without_an_active_assignment_and_missing_store_is_not_created()
        {
            using (var t = new TempDir())
            {
                var root = Path.Combine(t.Path, "store");
                Assert.Null(LocalDocumentStore.OpenExisting(root));
                Assert.False(Directory.Exists(root)); // 件数を見るだけで保管庫を作らない

                SalesProject project;
                using (var db = new AnkenDb(Path.Combine(t.Path, "a.db"))) project = db.AddSalesProject("ダミー案件", "技術", "", Now);
                var store = new LocalDocumentStore(root);
                var ids = Enumerable.Range(0, 3).Select(i =>
                {
                    var source = Path.Combine(t.Path, "DUMMY-" + i + ".txt");
                    File.WriteAllText(source, "ダミー" + i);
                    return store.Receive(source, Guid.NewGuid(), Now.AddMinutes(i)).Id;
                }).ToList();
                Assert.Equal(3, LocalDocumentStore.OpenExisting(root)!.CountUnassigned());

                store.Assign(ids[0], project, "技術", "ダミー", Now.AddHours(1));
                store.Assign(ids[1], project, "技術", "ダミー", Now.AddHours(1));
                store.Unassign(ids[1], project, "ダミーの解除", Now.AddHours(2));
                Assert.Equal(2, LocalDocumentStore.OpenExisting(root)!.CountUnassigned());
            }
        }
    }
}
