using System;
using System.IO;
using AnkenDesk.Core;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>起動時のメール追跡を行うかの判断と、結果の表示（ダミーデータのみ）。</summary>
    public sealed class MailCatchUpTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);

        [Fact]
        public void Catch_up_runs_only_when_chosen_and_something_is_tracked()
        {
            Assert.Equal("", MailCatchUp.SkipReason(false, 3)); // 初期値（行わない）では何も表示しない
            Assert.Contains("追跡中の会話がない", MailCatchUp.SkipReason(true, 0));
            Assert.Null(MailCatchUp.SkipReason(true, 1));

            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                Assert.Null(db.GetSetting(MailCatchUp.SettingKey)); // 設定の初期値は「行わない」
                var project = db.AddSalesProject("ダミー案件", "技術", "", Now);
                var watch = db.AddMailWatch(project.Id, new InboundMail { StoreId = "dummy-store", ConversationId = "thread-1", Subject = "ダミー" }, Now.AddDays(-30));
                Assert.Equal(1, MailCatchUp.EnabledWatches(db));
                db.SetMailWatchEnabled(watch.Id, false);
                Assert.Equal(0, MailCatchUp.EnabledWatches(db)); // 停止中の会話は数えない
            }
        }

        [Fact]
        public void The_result_line_says_counts_and_marks_errors_with_text()
        {
            var ok = new MailSyncResult();
            var line = MailCatchUp.Describe(ok, Now);
            Assert.Contains("取得 0件", line);
            Assert.DoesNotContain("エラー", line);
            Assert.DoesNotContain("候補", line); // 候補が無いときは書かない

            var failed = new MailSyncResult();
            failed.Errors.Add("ダミーのエラー");
            Assert.Contains("▲ エラー 1件", MailCatchUp.Describe(failed, Now)); // 色だけでなく記号と文字で示す
        }
    }
}
