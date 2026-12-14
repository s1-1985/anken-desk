using System;
using System.Collections.Generic;
using System.Linq;

namespace AnkenDesk.Core
{
    /// <summary>
    /// アプリを開いている間の定期的なメール追跡（DECISIONS.md 24「アプリ全体の定期収集」の一部。AIは使わない）。
    /// 設定で選んだときだけ行う（初期値は行わない）。Outlookは起動しない（起動中のときだけつなぐ）。
    /// 常駐・タスクトレイは扱わない（アプリを閉じたら止まる）。MAIL_PERIODIC_TRACKING.md
    /// </summary>
    public static class MailPeriodicTracking
    {
        public const string SettingKey = "track_mail_periodically";
        public const string IntervalKey = "track_mail_interval_minutes";

        /// <summary>選べる間隔（分）。</summary>
        public static readonly IReadOnlyList<int> IntervalChoices = new[] { 15, 30, 60 };

        public const int DefaultIntervalMinutes = 30;

        /// <summary>保存された間隔を読む。空・不正・選択肢外は既定（30分）。</summary>
        public static int ParseInterval(string? stored)
        {
            int minutes;
            return int.TryParse(stored, out minutes) && IntervalChoices.Contains(minutes) ? minutes : DefaultIntervalMinutes;
        }

        /// <summary>
        /// 今、定期の追跡を始めるか。lastStarted は前回始めた時刻（起動時の追跡を含む。まだなら起動した時刻）。
        /// 時計が戻った（lastStartedが未来）ときは、間隔の分だけ待ち直すのではなく今始める。
        /// </summary>
        public static bool IsDue(bool enabled, int enabledWatches, int intervalMinutes, DateTimeOffset lastStarted, DateTimeOffset now)
        {
            if (!enabled || enabledWatches == 0) return false;
            if (lastStarted > now) return true;
            return now - lastStarted >= TimeSpan.FromMinutes(intervalMinutes);
        }

        /// <summary>結果の短い表示（左メニューの下に出す。起動時の追跡と同じ欄）。</summary>
        public static string Describe(MailSyncResult result, DateTimeOffset finishedAt) => MailCatchUp.Describe(result, finishedAt, "定期");

        /// <summary>Outlookが起動していなかったときの表示。次の回にまた試す。</summary>
        public static string DescribeOutlookNotRunning(DateTimeOffset at, int intervalMinutes) =>
            "メール追跡（定期） " + at.ToLocalTime().ToString("HH:mm") + "\r\nOutlookが起動していないため見送り（" + intervalMinutes + "分後にまた試す）";
    }
}
