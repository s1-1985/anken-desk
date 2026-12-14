using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AnkenDesk.Core
{
    /// <summary>
    /// データ一式の控え（WorkspaceBackup）の催促と、起動時の自動の控え（DECISIONS.md 29「バックアップ」の一部。AIは使わない）。
    /// 最後に控えを作った時刻を settings に残し、選んだ日数が過ぎたらホームで知らせる。
    /// 自動の控えは本人が保存先を選んでONにしたときだけ、起動時に作る。古い控えは消さない（取り消せない操作のため）。BACKUP_REMINDER.md
    /// </summary>
    public static class BackupReminder
    {
        public const string LastAtKey = "workspace_backup_last_at";
        public const string IntervalKey = "workspace_backup_interval_days";
        public const string AutoKey = "workspace_backup_auto";
        public const string DestinationKey = "workspace_backup_destination";

        /// <summary>選べる間隔（日）。0は「催促しない」（自動の控えも作らない）。</summary>
        public static readonly IReadOnlyList<int> IntervalChoices = new[] { 0, 1, 3, 7, 14, 30 };

        public const int DefaultIntervalDays = 7;

        /// <summary>保存された間隔を読む。空・不正・選択肢外は既定（7日）。</summary>
        public static int ParseInterval(string? stored)
        {
            int days;
            return int.TryParse(stored, NumberStyles.Integer, CultureInfo.InvariantCulture, out days) && IntervalChoices.Contains(days) ? days : DefaultIntervalDays;
        }

        public static string IntervalLabel(int days) => days == 0 ? "催促しない" : days + "日ごと";

        /// <summary>最後に控えを作った時刻。記録がない・読めないときは null。</summary>
        public static DateTimeOffset? LastAt(AnkenDb db) => ParseLastAt(db.GetSetting(LastAtKey));

        public static DateTimeOffset? ParseLastAt(string? stored)
        {
            DateTimeOffset at;
            return DateTimeOffset.TryParse(stored, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out at) ? at : (DateTimeOffset?)null;
        }

        /// <summary>控えを作り終えた（検証まで済んだ）ときに呼ぶ。手動・自動のどちらでも。</summary>
        public static void RecordSuccess(AnkenDb db, DateTimeOffset at) =>
            db.SetSetting(LastAtKey, at.ToString("O", CultureInfo.InvariantCulture));

        /// <summary>
        /// 催促する時期か。間隔0は催促しない。記録がなければ催促する。
        /// 時計が戻って最後の時刻が未来になったときは、1日を超えてずれていれば記録が当てにならないので催促する。
        /// </summary>
        public static bool IsDue(int intervalDays, DateTimeOffset? lastAt, DateTimeOffset now)
        {
            if (intervalDays <= 0) return false;
            if (lastAt == null) return true;
            if (lastAt.Value > now) return lastAt.Value - now > TimeSpan.FromDays(1);
            return now - lastAt.Value >= TimeSpan.FromDays(intervalDays);
        }

        /// <summary>起動時に自動で控えを作るか。本人がONにし、保存先を選び、間隔が過ぎているときだけ。</summary>
        public static bool IsAutoDue(bool auto, string? destination, int intervalDays, DateTimeOffset? lastAt, DateTimeOffset now) =>
            auto && !string.IsNullOrWhiteSpace(destination) && IsDue(intervalDays, lastAt, now);

        /// <summary>ホームの帯に出す文。</summary>
        public static string ReminderText(DateTimeOffset? lastAt, DateTimeOffset now)
        {
            if (lastAt == null) return "データ一式の控えの記録がまだない";
            var days = Math.Max(0, (int)Math.Floor((now - lastAt.Value).TotalDays));
            return "データ一式の控えを最後に作ってから" + days + "日たった（" + lastAt.Value.ToLocalTime().ToString("M/d", CultureInfo.InvariantCulture) + "）";
        }

        /// <summary>最後の控えの短い表示（控えの画面）。</summary>
        public static string DescribeLast(DateTimeOffset? lastAt) =>
            lastAt == null ? "最後の控え：記録なし（この機能より前に作った控えは数えていない）"
                : "最後の控え：" + lastAt.Value.ToLocalTime().ToString("yyyy/M/d HH:mm", CultureInfo.InvariantCulture);
    }
}
