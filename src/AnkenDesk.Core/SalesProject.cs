using System;

namespace AnkenDesk.Core
{
    /// <summary>案件（営業案件）。得意先（会社）の下に置き、子の案件を持てる。既存の品番別見積AnkenRecordとは別の管理単位。</summary>
    public sealed class SalesProject
    {
        public Guid Id { get; internal set; }
        public string Name { get; internal set; } = "";
        public string Kind { get; internal set; } = "";
        /// <summary>目的・メモ（従来からの欄）。</summary>
        public string Purpose { get; internal set; } = "";

        /// <summary>戦略・方針。schema 15以降。</summary>
        public string Strategy { get; internal set; } = "";

        /// <summary>制約・前提。schema 15以降。</summary>
        public string Constraints { get; internal set; } = "";

        /// <summary>案件のフォルダ（Work spaceからの相対パス）。空はまだ作っていない。schema 16以降。</summary>
        public string FolderPath { get; internal set; } = "";
        public bool IsClosed { get; internal set; }
        public long Revision { get; internal set; }
        public DateTimeOffset CreatedAt { get; internal set; }
        public DateTimeOffset UpdatedAt { get; internal set; }
        public int QuoteCount { get; internal set; }

        /// <summary>親案件。nullは得意先の直下の案件。schema 12以降。</summary>
        public Guid? ParentId { get; internal set; }

        /// <summary>得意先（会社）。nullは未設定（移行時に決められなかった案件など）。</summary>
        public long? CustomerId { get; internal set; }

        public string CustomerName { get; internal set; } = "";

        /// <summary>期限（任意）。</summary>
        public DateTime? DueDate { get; internal set; }

        /// <summary>直下の子の案件の数。</summary>
        public int ChildCount { get; internal set; }

        /// <summary>見積の無い品番の数。</summary>
        public int PartCount { get; internal set; }
    }
}
