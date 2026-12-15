using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>相談準備へ共通知識を渡す（DECISIONS 27、KNOWLEDGE_LIBRARY.md）。データはすべてダミー。</summary>
    public sealed class KnowledgeConsultationTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.FromHours(9));

        private sealed class Fixture : IDisposable
        {
            public TempDir Temp { get; } = new TempDir();
            public AnkenDb Db { get; }
            public LocalDocumentStore Store { get; }
            public SalesProject Project { get; }
            public Fixture()
            {
                Db = new AnkenDb(Path.Combine(Temp.Path, "app.db"));
                Store = new LocalDocumentStore(Path.Combine(Temp.Path, "store"));
                Project = Db.AddSalesProject("ダミー相談案件", "見積", "", Now);
            }
            public KnowledgeEntry Add(string title, string body, DateTime? until = null, string category = "材料") =>
                Db.AddKnowledge(new KnowledgeInput { Category = category, Title = title, Body = body, Source = "ダミー出典", ValidUntil = until }, Now);
            public string Build(IReadOnlyList<KnowledgeEntry>? knowledge) =>
                Store.BuildProjectConsultationContext(Db.ListProjectProgress(Now.Date).Single(p => p.Project.Id == Project.Id),
                    Array.Empty<long>(), new Dictionary<string, long>(), new Dictionary<string, string>(),
                    false, false, false, null, knowledge, Now);
            public void Dispose() { Db.Dispose(); Temp.Dispose(); }
        }

        [Fact]
        public void Only_selected_knowledge_is_included_with_its_version_and_expiry_state()
        {
            using (var f = new Fixture())
            {
                var expired = f.Add("ダミー旧規格", "EXPIRED-BODY", Now.Date.AddDays(-3), "規格");
                var current = f.Add("ダミー材料", "CURRENT-BODY");
                f.Add("ダミー未選択", "UNSELECTED-BODY");

                Assert.DoesNotContain("共通知識", f.Build(null));

                var picked = f.Db.KnowledgeForConsultation(new Dictionary<Guid, int> { [expired.Id] = 1, [current.Id] = 1 });
                var text = f.Build(picked);
                Assert.Contains("本人が選択した共通知識", text);
                Assert.Contains("EXPIRED-BODY", text);
                Assert.Contains("CURRENT-BODY", text);
                Assert.DoesNotContain("UNSELECTED-BODY", text);
                Assert.Contains("知識ID: " + expired.Id.ToString("N") + " / 版: 1 / 分類: 規格 / 有効期限: " + Now.Date.AddDays(-3).ToString("yyyy-MM-dd") + " / 状態: 期限切れ", text);
                Assert.Contains("分類: 材料 / 有効期限: 無期限 / 状態: 有効", text);
                Assert.Contains("出典: ダミー出典", text);
                // 分類の並び（材料→規格）で並べる
                Assert.True(text.IndexOf("CURRENT-BODY", StringComparison.Ordinal) < text.IndexOf("EXPIRED-BODY", StringComparison.Ordinal));
            }
        }

        [Fact]
        public void Knowledge_revised_or_archived_after_selection_is_refused()
        {
            using (var f = new Fixture())
            {
                var revised = f.Add("ダミー改訂", "版1");
                f.Db.ReviseKnowledge(revised.Id, 1, new KnowledgeInput { Category = "材料", Title = "ダミー改訂", Body = "版2", Reason = "ダミー理由" }, Now);
                Assert.Throws<InvalidOperationException>(() => f.Db.KnowledgeForConsultation(new Dictionary<Guid, int> { [revised.Id] = 1 }));
                Assert.Contains("版2", f.Build(f.Db.KnowledgeForConsultation(new Dictionary<Guid, int> { [revised.Id] = 2 })));

                var archived = f.Add("ダミー廃止", "本文");
                f.Db.SetKnowledgeArchived(archived.Id, true);
                Assert.Throws<InvalidOperationException>(() => f.Db.KnowledgeForConsultation(new Dictionary<Guid, int> { [archived.Id] = 1 }));
                Assert.Throws<InvalidOperationException>(() => f.Db.KnowledgeForConsultation(new Dictionary<Guid, int> { [Guid.NewGuid()] = 1 }));
            }
        }

        [Fact]
        public void More_than_the_limit_is_refused()
        {
            using (var f = new Fixture())
            {
                var selected = Enumerable.Range(1, KnowledgeEntry.ConsultationMax + 1).ToDictionary(i => f.Add("ダミー" + i, "本文").Id, i => 1);
                Assert.Throws<ArgumentException>(() => f.Db.KnowledgeForConsultation(selected));
                var all = f.Db.ListKnowledge(null, null, false, Now.Date);
                Assert.Throws<ArgumentException>(() => f.Build(all));
                Assert.Contains("未選択。", f.Build(Array.Empty<KnowledgeEntry>()));
            }
        }
    }
}
