using System;
using System.IO;
using AnkenDesk.Core;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>アプリを開いている間の定期的なメール追跡を、いつ行うかの判断と表示（ダミーデータのみ）。</summary>
    public sealed class MailPeriodicTrackingTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);

        [Fact]
        public void Periodic_tracking_runs_only_when_chosen_something_is_tracked_and_the_interval_passed()
        {
            Assert.False(MailPeriodicTracking.IsDue(false, 3, 30, Now.AddHours(-5), Now)); // 初期値（行わない）
            Assert.False(MailPeriodicTracking.IsDue(true, 0, 30, Now.AddHours(-5), Now)); // 追跡中の会話がない
            Assert.False(MailPeriodicTracking.IsDue(true, 1, 30, Now.AddMinutes(-29), Now));
            Assert.True(MailPeriodicTracking.IsDue(true, 1, 30, Now.AddMinutes(-30), Now));
            Assert.True(MailPeriodicTracking.IsDue(true, 1, 15, Now.AddMinutes(-16), Now));
            Assert.False(MailPeriodicTracking.IsDue(true, 1, 60, Now.AddMinutes(-59), Now));
            Assert.True(MailPeriodicTracking.IsDue(true, 1, 60, Now.AddMinutes(5), Now)); // 時計が戻ったときは待ち続けない
        }

        [Fact]
        public void The_interval_is_one_of_the_choices_and_defaults_to_30_minutes()
        {
            Assert.Equal(30, MailPeriodicTracking.ParseInterval(null));
            Assert.Equal(30, MailPeriodicTracking.ParseInterval(""));
            Assert.Equal(30, MailPeriodicTracking.ParseInterval("abc"));
            Assert.Equal(30, MailPeriodicTracking.ParseInterval("1")); // 選択肢にない短い間隔は使わない
            Assert.Equal(15, MailPeriodicTracking.ParseInterval("15"));
            Assert.Equal(60, MailPeriodicTracking.ParseInterval("60"));

            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                Assert.Null(db.GetSetting(MailPeriodicTracking.SettingKey)); // 設定の初期値は「行わない」
                Assert.Null(db.GetSetting(MailPeriodicTracking.IntervalKey));
                Assert.NotEqual(MailCatchUp.SettingKey, MailPeriodicTracking.SettingKey); // 起動時の追跡とは別に選ぶ
            }
        }

        [Fact]
        public void The_result_line_is_labeled_periodic_and_startup_stays_as_before()
        {
            var result = new MailSyncResult();
            Assert.StartsWith("メール追跡（定期） ", MailPeriodicTracking.Describe(result, Now));
            Assert.StartsWith("メール追跡（起動時） ", MailCatchUp.Describe(result, Now));
            Assert.Contains("取得 0件", MailPeriodicTracking.Describe(result, Now));

            result.Errors.Add("ダミーのエラー");
            Assert.Contains("▲ エラー 1件", MailPeriodicTracking.Describe(result, Now));

            var skipped = MailPeriodicTracking.DescribeOutlookNotRunning(Now, 15);
            Assert.Contains("Outlookが起動していないため見送り", skipped);
            Assert.Contains("15分後", skipped);
        }
    }
}
