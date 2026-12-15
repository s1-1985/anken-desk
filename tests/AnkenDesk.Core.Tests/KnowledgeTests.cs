using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>共通知識ライブラリ（DECISIONS 27、KNOWLEDGE_LIBRARY.md）。ダミーの知識だけを使う。</summary>
    public sealed class KnowledgeTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.FromHours(9));
        private static readonly DateTime Today = new DateTime(2026, 12, 15);

        private static KnowledgeInput Input(string title, string category = "材料", string body = "ダミーの本文", DateTime? until = null, string reason = "")
            => new KnowledgeInput { Category = category, Title = title, Body = body, Source = "ダミー資料", ValidUntil = until, Reason = reason };

        [Fact]
        public void Knowledge_is_added_revised_as_new_versions_and_keeps_the_old_ones()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var k = db.AddKnowledge(Input("ダミー材料Aの特性", body: "引張強さは目安X"), Now);
                Assert.Equal(1, k.Revision);
                Assert.Equal("", k.Reason);

                Assert.Throws<ArgumentException>(() => db.ReviseKnowledge(k.Id, 1, Input("ダミー材料Aの特性", body: "直した"), Now.AddDays(1))); // 理由が無い
                var v2 = db.ReviseKnowledge(k.Id, 1, Input("ダミー材料Aの特性", body: "引張強さは目安Y", reason: "改訂版の資料で数値が変わった"), Now.AddDays(1));
                Assert.Equal(2, v2.Revision);
                Assert.Equal("引張強さは目安Y", db.GetKnowledge(k.Id)!.Body);

                // 古い版を開いたまま直そうとすると、ほかの画面の変更を上書きしない
                Assert.Throws<InvalidOperationException>(() => db.ReviseKnowledge(k.Id, 1, Input("ダミー材料Aの特性", body: "古い画面から", reason: "x"), Now.AddDays(2)));

                // 中身が同じなら版を増やさない
                Assert.Equal(2, db.ReviseKnowledge(k.Id, 2, Input("ダミー材料Aの特性", body: "引張強さは目安Y\r\n", reason: "同じ"), Now.AddDays(3)).Revision);

                var history = db.KnowledgeHistory(k.Id);
                Assert.Equal(new[] { 2, 1 }, history.Select(h => h.Revision));
                Assert.Equal("引張強さは目安X", history[1].Body);
                Assert.Equal("改訂版の資料で数値が変わった", history[0].Reason);
                Assert.Equal(Now, history[0].CreatedAt);
                Assert.Equal(Now.AddDays(1), history[0].UpdatedAt);
            }
        }

        [Fact]
        public void Input_is_checked()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                Assert.Throws<ArgumentException>(() => db.AddKnowledge(Input("題名", category: "登録の無い分類"), Now));
                Assert.Throws<ArgumentException>(() => db.AddKnowledge(Input("  "), Now));
                Assert.Throws<ArgumentException>(() => db.AddKnowledge(Input(new string('あ', KnowledgeEntry.MaxTitle + 1)), Now));
                Assert.Throws<ArgumentException>(() => db.AddKnowledge(Input("題名", body: new string('あ', KnowledgeEntry.MaxBody + 1)), Now));
                Assert.Empty(db.ListKnowledge(null, null, true, Today));
            }
        }

        [Fact]
        public void The_list_is_filtered_by_category_and_words_and_puts_expired_or_expiring_first()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var plain = db.AddKnowledge(Input("ダミー工法の手順", category: "工法", body: "ダミーの溶接手順"), Now);
                var expired = db.AddKnowledge(Input("ダミー規格の旧版", category: "規格", until: Today.AddDays(-3)), Now);
                var soon = db.AddKnowledge(Input("ダミー規定の改訂予定", category: "社内規定", until: Today.AddDays(10)), Now);
                var later = db.AddKnowledge(Input("ダミー法令の確認", category: "法令", until: Today.AddDays(200)), Now.AddMinutes(1));

                var all = db.ListKnowledge(null, null, false, Today);
                Assert.Equal(new[] { expired.Id, soon.Id, later.Id, plain.Id }, all.Select(k => k.Id));
                Assert.Equal("▲ 期限切れ（3日超過）", all[0].ExpiryLabel(Today));
                Assert.Equal("○ 期限まで10日", all[1].ExpiryLabel(Today));
                Assert.Equal("", all[2].ExpiryLabel(Today));

                Assert.Equal(new[] { plain.Id }, db.ListKnowledge("工法", null, false, Today).Select(k => k.Id));
                Assert.Equal(new[] { plain.Id }, db.ListKnowledge(null, "溶接　ダミー", false, Today).Select(k => k.Id)); // 全角空白で区切っても全部の語を含むもの
                Assert.Empty(db.ListKnowledge(null, "溶接 存在しない語", false, Today));
                Assert.Equal(4, db.ListKnowledge(null, "ダミー資料", false, Today).Count); // 出典も探す

                db.SetKnowledgeArchived(expired.Id, true);
                Assert.DoesNotContain(db.ListKnowledge(null, null, false, Today), k => k.Id == expired.Id);
                var withArchived = db.ListKnowledge(null, null, true, Today);
                Assert.Equal(expired.Id, withArchived.Last().Id); // 廃止は最後に
                db.SetKnowledgeArchived(expired.Id, false);
                Assert.Equal(expired.Id, db.ListKnowledge(null, null, false, Today).First().Id);
            }
        }

        [Fact]
        public void A_schema_17_database_upgrades_and_keeps_the_knowledge_in_the_backup()
        {
            using (var t = new TempDir())
            {
                var dbPath = Path.Combine(t.Path, "a.db");
                using (var db = new AnkenDb(dbPath)) db.AddSalesProject("ダミー案件", "技術", "", Now);
                Execute(dbPath, "DROP TABLE knowledge_revision; DROP TABLE knowledge_entry; PRAGMA user_version=17");
                using (var db = new AnkenDb(dbPath))
                {
                    Assert.NotNull(db.LastMigrationBackupPath);
                    Assert.Empty(db.ListKnowledge(null, null, true, Today));
                    db.AddKnowledge(Input("ダミー知識"), Now);
                }
                Assert.Equal(18L, Scalar(dbPath, "PRAGMA user_version"));
                using (var db = new AnkenDb(dbPath)) Assert.Single(db.ListKnowledge(null, null, true, Today)); // 開き直しても残る
            }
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
