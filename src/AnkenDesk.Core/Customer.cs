namespace AnkenDesk.Core
{
    /// <summary>得意先（会社）。案件の一番上。既存の「得意先・種別」（Client）は、いずれかの得意先に属する。</summary>
    public sealed class Customer
    {
        public long Id { get; internal set; }
        public string Name { get; internal set; } = "";

        /// <summary>この得意先に属する「得意先・種別」の数。</summary>
        public int ClientCount { get; internal set; }

        /// <summary>この得意先の案件の数（子の案件を含む）。</summary>
        public int ProjectCount { get; internal set; }
    }

    /// <summary>見積の無い品番。案件に「品番だけ」を置くときに使う。見積のある品番は、案件への見積の関連付けで表す。</summary>
    public sealed class ProjectPart
    {
        public System.Guid Id { get; internal set; }
        public System.Guid ProjectId { get; internal set; }
        public string PartNumber { get; internal set; } = "";
        public string PartName { get; internal set; } = "";
        public System.DateTimeOffset CreatedAt { get; internal set; }
    }
}
