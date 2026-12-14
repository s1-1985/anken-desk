using System;
using System.IO;
using AnkenDesk.Core;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>データ一式の控えの催促と、起動時の自動の控えをいつ作るかの判断（ダミーデータのみ）。</summary>
    public sealed class BackupReminderTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);

        [Fact]
        public void The_reminder_comes_when_no_backup_is_recorded_or_the_interval_passed()
        {
            Assert.True(BackupReminder.IsDue(7, null, Now)); // 記録なし
            Assert.False(BackupReminder.IsDue(7, Now.AddDays(-6.9), Now));
            Assert.True(BackupReminder.IsDue(7, Now.AddDays(-7), Now));
            Assert.True(BackupReminder.IsDue(1, Now.AddHours(-25), Now));
            Assert.False(BackupReminder.IsDue(0, null, Now)); // 催促しない
            Assert.False(BackupReminder.IsDue(0, Now.AddDays(-100), Now));
            Assert.False(BackupReminder.IsDue(7, Now.AddHours(3), Now)); // 時計の小さなずれ
            Assert.True(BackupReminder.IsDue(7, Now.AddDays(3), Now)); // 記録が大きく未来：当てにならないので催促する
        }

        [Fact]
        public void Automatic_backup_needs_the_switch_a_destination_and_the_interval()
        {
            Assert.False(BackupReminder.IsAutoDue(false, @"D:\控え", 7, null, Now)); // 初期値（作らない）
            Assert.False(BackupReminder.IsAutoDue(true, null, 7, null, Now));
            Assert.False(BackupReminder.IsAutoDue(true, "  ", 7, null, Now));
            Assert.False(BackupReminder.IsAutoDue(true, @"D:\控え", 0, null, Now));
            Assert.False(BackupReminder.IsAutoDue(true, @"D:\控え", 7, Now.AddDays(-2), Now));
            Assert.True(BackupReminder.IsAutoDue(true, @"D:\控え", 7, Now.AddDays(-8), Now));
            Assert.True(BackupReminder.IsAutoDue(true, @"D:\控え", 7, null, Now));
        }

        [Fact]
        public void The_interval_is_one_of_the_choices_and_defaults_to_7_days()
        {
            Assert.Equal(7, BackupReminder.ParseInterval(null));
            Assert.Equal(7, BackupReminder.ParseInterval("x"));
            Assert.Equal(7, BackupReminder.ParseInterval("5"));
            Assert.Equal(0, BackupReminder.ParseInterval("0"));
            Assert.Equal(30, BackupReminder.ParseInterval("30"));
            Assert.Equal("催促しない", BackupReminder.IntervalLabel(0));
            Assert.Equal("14日ごと", BackupReminder.IntervalLabel(14));
        }

        [Fact]
        public void The_last_backup_time_is_kept_in_settings_and_shown_in_days()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                Assert.Null(BackupReminder.LastAt(db));
                Assert.Equal("データ一式の控えの記録がまだない", BackupReminder.ReminderText(null, Now));
                BackupReminder.RecordSuccess(db, Now.AddDays(-12).AddHours(-1));
                var last = BackupReminder.LastAt(db);
                Assert.Equal(Now.AddDays(-12).AddHours(-1), last);
                Assert.StartsWith("データ一式の控えを最後に作ってから12日たった（", BackupReminder.ReminderText(last, Now));
                Assert.Null(BackupReminder.ParseLastAt("壊れた値"));
            }
        }
    }
}
