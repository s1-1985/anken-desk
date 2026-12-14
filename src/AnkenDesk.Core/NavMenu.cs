using System;

namespace AnkenDesk.Core
{
    /// <summary>
    /// 左メニューを畳んでおくか（2026-12-14、Yasuの選択）。狭い画面（1366×768など）で、
    /// 見積の新旧比較などの表に幅を回すためのもの。初期値は広げる。次に開いたときも同じ状態にする。
    /// </summary>
    public static class NavMenu
    {
        public const string CollapsedKey = "nav_collapsed";

        /// <summary>広げたときの幅。最長の項目が1行に収まる幅（2026-12-11に290へ広げた）。</summary>
        public const int ExpandedWidth = 290;

        /// <summary>畳んだときの幅。広げるボタンだけを置く。</summary>
        public const int CollapsedWidth = 56;

        /// <summary>保存値から畳むかを決める。"1" だけが畳む。未設定・不明な値は広げる。</summary>
        public static bool IsCollapsed(string? stored) => stored?.Trim() == "1";

        public static string Store(bool collapsed) => collapsed ? "1" : "0";

        public static bool IsCollapsed(AnkenDb db)
        {
            if (db == null) throw new ArgumentNullException(nameof(db));
            return IsCollapsed(db.GetSetting(CollapsedKey));
        }

        public static void Set(AnkenDb db, bool collapsed)
        {
            if (db == null) throw new ArgumentNullException(nameof(db));
            db.SetSetting(CollapsedKey, Store(collapsed));
        }
    }
}
