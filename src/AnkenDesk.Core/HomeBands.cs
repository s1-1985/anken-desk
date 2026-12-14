using System;
using System.Collections.Generic;

namespace AnkenDesk.Core
{
    /// <summary>
    /// ホームの帯（営業案件の期限・固定した案件・新着のメール・控えの催促）を出すか（DECISIONS.md 28「表示項目のカスタマイズ」の一部）。
    /// 初期値はすべて出す。出さないにした帯は、該当があっても出ない（データは変わらない）。HOME_BANDS.md
    /// </summary>
    public static class HomeBands
    {
        public const string ProjectDue = "home_band_project_due";
        public const string Pinned = "home_band_pinned";
        public const string NewMail = "home_band_new_mail";
        public const string Backup = "home_band_backup";

        /// <summary>設定画面に並べる順（キー、表示名）。</summary>
        public static readonly IReadOnlyList<KeyValuePair<string, string>> All = new[]
        {
            new KeyValuePair<string, string>(ProjectDue, "営業案件の期限（期限切れ・7日以内）"),
            new KeyValuePair<string, string>(Pinned, "固定した案件"),
            new KeyValuePair<string, string>(NewMail, "新着のメール"),
            new KeyValuePair<string, string>(Backup, "データ一式の控えの催促（自動の控えの失敗も含む）"),
        };

        /// <summary>保存値から、出すかを決める。未設定・不明な値は出す（"0" だけが出さない）。</summary>
        public static bool IsShown(string? stored) => stored?.Trim() != "0";

        public static string Store(bool shown) => shown ? "1" : "0";

        public static bool IsShown(AnkenDb db, string key)
        {
            if (db == null) throw new ArgumentNullException(nameof(db));
            Check(key);
            return IsShown(db.GetSetting(key));
        }

        public static void Set(AnkenDb db, string key, bool shown)
        {
            if (db == null) throw new ArgumentNullException(nameof(db));
            Check(key);
            db.SetSetting(key, Store(shown));
        }

        private static void Check(string key)
        {
            foreach (var band in All) if (band.Key == key) return;
            throw new ArgumentException("ホームの帯の名前が違います：" + key, nameof(key));
        }
    }
}
