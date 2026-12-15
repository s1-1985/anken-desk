using System;
using System.Collections.Generic;

namespace AnkenDesk.Core
{
    /// <summary>
    /// 共通知識ライブラリの1件（DECISIONS 27、KNOWLEDGE_LIBRARY.md）。案件をまたいで使う知識。
    /// 直すと新しい版になり、前の版は残る。値は今の版のもの。
    /// </summary>
    public sealed class KnowledgeEntry
    {
        public static IReadOnlyList<string> Categories { get; } = Array.AsReadOnly(new[] { "取引先", "材料", "工法", "規格", "法令", "社内規定", "調査結果", "その他" });

        /// <summary>有効期限が近いとみなす日数。</summary>
        public const int ExpiringDays = 30;
        /// <summary>相談準備で一度に選べる共通知識の件数。</summary>
        public const int ConsultationMax = 5;

        public const int MaxTitle = 200;
        public const int MaxBody = 20000;
        public const int MaxSource = 1000;
        public const int MaxReason = 2000;

        public Guid Id { get; internal set; }
        public int Revision { get; internal set; }
        public string Category { get; internal set; } = "";
        public string Title { get; internal set; } = "";
        public string Body { get; internal set; } = "";
        /// <summary>出典（資料名・URL・誰に聞いたかなど）。自由記述。</summary>
        public string Source { get; internal set; } = "";
        /// <summary>出典にした資料の保管庫の受領ID。無ければ空。</summary>
        public string SourceReceiptId { get; internal set; } = "";
        /// <summary>有効期限（この日まで有効）。無期限ならnull。</summary>
        public DateTime? ValidUntil { get; internal set; }
        /// <summary>この版を作った理由（最初の版は空でもよい）。</summary>
        public string Reason { get; internal set; } = "";
        public DateTimeOffset CreatedAt { get; internal set; }
        public DateTimeOffset UpdatedAt { get; internal set; }
        /// <summary>使わなくなった（廃止）。消さずに残す。</summary>
        public bool Archived { get; internal set; }

        /// <summary>期限の状態。色だけで示さないよう、記号と文字で返す。</summary>
        public string ExpiryLabel(DateTime today)
        {
            if (ValidUntil == null) return "";
            var days = (ValidUntil.Value.Date - today.Date).Days;
            if (days < 0) return "▲ 期限切れ（" + (-days) + "日超過）";
            if (days <= ExpiringDays) return "○ 期限まで" + days + "日";
            return "";
        }

        public bool IsExpired(DateTime today) => ValidUntil.HasValue && ValidUntil.Value.Date < today.Date;

        public bool IsExpiringOrExpired(DateTime today) => ValidUntil.HasValue && (ValidUntil.Value.Date - today.Date).Days <= ExpiringDays;
    }

    /// <summary>知識を登録・改訂するときの入力。</summary>
    public sealed class KnowledgeInput
    {
        public string Category { get; set; } = "その他";
        public string Title { get; set; } = "";
        public string Body { get; set; } = "";
        public string Source { get; set; } = "";
        public string SourceReceiptId { get; set; } = "";
        public DateTime? ValidUntil { get; set; }
        public string Reason { get; set; } = "";
    }
}
