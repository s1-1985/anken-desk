using System;
using System.Collections.Generic;
using System.Linq;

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
            new KeyValuePair<string, string>(ProjectDue, "営業案件の期限（期限切れ・3日以内）と、期限切れの確認事項"),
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

        /// <summary>帯の並び順を保存する設定キー。値はキーを「,」で区切ったもの。</summary>
        public const string OrderKey = "home_band_order";

        /// <summary>保存値から並び順を決める。不明・重複のキーは捨て、足りない帯は初期の順で後ろに足す（いつも4つすべてが1回ずつ並ぶ）。</summary>
        public static IReadOnlyList<string> Order(string? stored)
        {
            var known = All.Select(b => b.Key).ToList();
            var result = new List<string>();
            foreach (var part in (stored ?? "").Split(','))
            {
                var key = part.Trim();
                if (known.Contains(key) && !result.Contains(key)) result.Add(key);
            }
            foreach (var key in known) if (!result.Contains(key)) result.Add(key);
            return result;
        }

        /// <summary>並び順を保存値にする。4つの帯をちょうど1回ずつ並べたものだけ受け付ける。</summary>
        public static string StoreOrder(IEnumerable<string> keys)
        {
            if (keys == null) throw new ArgumentNullException(nameof(keys));
            var list = keys.ToList();
            if (list.Count != All.Count || list.Distinct().Count() != list.Count) throw new ArgumentException("ホームの帯は、すべてを1回ずつ並べてください。", nameof(keys));
            foreach (var key in list) Check(key);
            return string.Join(",", list);
        }

        public static IReadOnlyList<string> Order(AnkenDb db)
        {
            if (db == null) throw new ArgumentNullException(nameof(db));
            return Order(db.GetSetting(OrderKey));
        }

        public static void SetOrder(AnkenDb db, IEnumerable<string> keys)
        {
            if (db == null) throw new ArgumentNullException(nameof(db));
            db.SetSetting(OrderKey, StoreOrder(keys));
        }

        /// <summary>設定画面に出す帯の名前。</summary>
        public static string Label(string key)
        {
            foreach (var band in All) if (band.Key == key) return band.Value;
            throw new ArgumentException("ホームの帯の名前が違います：" + key, nameof(key));
        }

        private static void Check(string key)
        {
            foreach (var band in All) if (band.Key == key) return;
            throw new ArgumentException("ホームの帯の名前が違います：" + key, nameof(key));
        }
    }
}
