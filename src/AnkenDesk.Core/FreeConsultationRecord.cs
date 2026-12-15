using System;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;

namespace AnkenDesk.Core
{
    /// <summary>
    /// 案件を決めずに行った手動AI相談の記録（DECISIONS 22「自由相談を後から案件に紐付け」）。
    /// 保存後は書き換えない。案件に紐付けると、同じ相談IDの案件の相談記録が別に作られる。
    /// </summary>
    [DataContract]
    public sealed class FreeConsultationRecord
    {
        [DataMember(IsRequired = true)] public int Version { get; set; } = 1;
        [DataMember(IsRequired = true)] public string RequestId { get; set; } = "";
        [DataMember(IsRequired = true)] public string CreatedAt { get; set; } = "";
        [DataMember(IsRequired = true)] public string RecordedAt { get; set; } = "";
        [DataMember(IsRequired = true)] public string Question { get; set; } = "";
        [DataMember(IsRequired = true)] public string Context { get; set; } = "";
        [DataMember(IsRequired = true)] public string CopyPreview { get; set; } = "";
        [DataMember(IsRequired = true)] public string Response { get; set; } = "";
        public string Title => Question.Replace('\r', ' ').Replace('\n', ' ').Substring(0, Math.Min(80, Question.Length));
        public string Transcript()
        {
            var exchange = new ManualAiExchange(Guid.ParseExact(RequestId, "N"), Question, Context,
                DateTimeOffset.ParseExact(CreatedAt, "O", CultureInfo.InvariantCulture));
            if (CopyPreview != exchange.Preview) throw new InvalidDataException("保存した相談全文と構成情報が一致しません。形式の互換性を確認してください。");
            return "保存先: 自由相談（案件未指定）\n\n" + exchange.Transcript(Response,
                DateTimeOffset.ParseExact(RecordedAt, "O", CultureInfo.InvariantCulture));
        }
    }

    /// <summary>自由相談の一覧の1行。紐付け先は案件の相談記録から求める（自由相談の記録は書き換えない）。</summary>
    public sealed class FreeConsultationItem
    {
        public FreeConsultationRecord Record { get; internal set; } = null!;
        public string LinkedProjectId { get; internal set; } = "";
        public string LinkedProjectName { get; internal set; } = "";
        public bool IsLinked => LinkedProjectId.Length > 0;
    }
}
