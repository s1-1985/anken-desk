using System;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;

namespace AnkenDesk.Core
{
    [DataContract]
    public sealed class ProjectConsultationRecord
    {
        [DataMember(IsRequired = true)] public int Version { get; set; } = 1;
        [DataMember(IsRequired = true)] public string RequestId { get; set; } = "";
        [DataMember(IsRequired = true)] public string ProjectId { get; set; } = "";
        [DataMember(IsRequired = true)] public string ProjectName { get; set; } = "";
        [DataMember(IsRequired = true)] public string CreatedAt { get; set; } = "";
        [DataMember(IsRequired = true)] public string RecordedAt { get; set; } = "";
        [DataMember(IsRequired = true)] public string Question { get; set; } = "";
        [DataMember(IsRequired = true)] public string Context { get; set; } = "";
        [DataMember(IsRequired = true)] public string CopyPreview { get; set; } = "";
        [DataMember(IsRequired = true)] public string Response { get; set; } = "";
        public string Title => Question.Replace('\r', ' ').Replace('\n', ' ').Substring(0, Math.Min(80, Question.Length));
        public string Status => "未確認・未承認";
        public string Transcript()
        {
            var exchange = new ManualAiExchange(Guid.ParseExact(RequestId, "N"), Question, Context,
                DateTimeOffset.ParseExact(CreatedAt, "O", CultureInfo.InvariantCulture));
            if (CopyPreview != exchange.Preview) throw new InvalidDataException("保存した相談全文と構成情報が一致しません。形式の互換性を確認してください。");
            return "保存先案件ID: " + ProjectId + "\n\n" + exchange.Transcript(Response,
                DateTimeOffset.ParseExact(RecordedAt, "O", CultureInfo.InvariantCulture));
        }
    }
    public sealed class ConsultationWriteResult
    {
        public ProjectConsultationRecord Record { get; internal set; } = null!;
        public string ViewError { get; internal set; } = "";
    }
}
