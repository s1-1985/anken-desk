using System;

namespace AnkenDesk.Core
{
    /// <summary>営業案件（親）。既存の品番別見積AnkenRecordとは別の管理単位。</summary>
    public sealed class SalesProject
    {
        public Guid Id { get; internal set; }
        public string Name { get; internal set; } = "";
        public string Kind { get; internal set; } = "";
        public string Purpose { get; internal set; } = "";
        public bool IsClosed { get; internal set; }
        public long Revision { get; internal set; }
        public DateTimeOffset CreatedAt { get; internal set; }
        public DateTimeOffset UpdatedAt { get; internal set; }
        public int QuoteCount { get; internal set; }
    }
}
