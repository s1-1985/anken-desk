using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace AnkenDesk.Core
{
    /// <summary>1つの営業案件で同じ調達先に催促する品番をまとめた、送信前の確認内容。</summary>
    public sealed class SupplierReminderDraft
    {
        private readonly Guid _projectId;
        private readonly long[] _quoteIds;
        public long SupplierId { get; }
        public string SupplierName { get; }
        public string ToAddress { get; }
        public string Subject => "お見積りのご回答について";
        public string Body { get; }
        public int Count => _quoteIds.Length;
        public bool HasValidAddress => MailSender.IsValidAddressList(ToAddress) &&
            !ToAddress.Any(c => c == ',' || char.IsControl(c));

        private SupplierReminderDraft(Guid projectId, Supplier supplier, IReadOnlyList<ProjectSupplierProgress> rows)
        {
            _projectId = projectId;
            _quoteIds = rows.Select(row => row.Quote.Id).ToArray();
            SupplierId = supplier.Id;
            SupplierName = supplier.Name;
            ToAddress = supplier.Email.Replace('；', ';').Trim();
            var body = new StringBuilder();
            body.AppendLine(SupplierName + " 御中").AppendLine()
                .AppendLine("いつもお世話になっております。").AppendLine()
                .AppendLine("先日お願いしました下記のお見積りについて、ご回答状況をお知らせいただけますでしょうか。")
                .AppendLine("お時間がかかる場合は、ご回答予定日をお知らせいただけますと幸いです。")
                .AppendLine();
            foreach (var row in rows)
            {
                body.Append("・").Append(row.PartNumber);
                if (!string.IsNullOrWhiteSpace(row.Quote.PartName)) body.Append("　").Append(row.Quote.PartName);
                body.Append("（依頼日 ").Append(DateText(row.SentAt!.Value))
                    .Append("／回答期限 ").Append(DateText(row.ReplyDueDate)).AppendLine("）");
            }
            body.AppendLine().AppendLine("お手数をおかけしますが、よろしくお願いいたします。");
            Body = body.ToString();
        }

        public static IReadOnlyList<SupplierReminderDraft> ForProject(ProjectProgress progress, IEnumerable<Supplier> suppliers)
        {
            var master = suppliers.ToDictionary(s => s.Id);
            return progress.Details.Where(row => row.CanRemind && row.Supplier != null)
                .GroupBy(row => row.Supplier!.SupplierId)
                .Where(group => master.ContainsKey(group.Key))
                .Select(group => new SupplierReminderDraft(progress.Project.Id, master[group.Key],
                    group.OrderBy(row => row.ReplyDueDate).ThenBy(row => row.Quote.Id).ToList()))
                .OrderBy(draft => draft.SupplierName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(draft => draft.SupplierId)
                .ToList();
        }

        /// <summary>見せた宛先・品番・文面が現在も一致する場合だけ、Outlook用データを返す。</summary>
        public MailRequest Confirm(ProjectProgress current, IEnumerable<Supplier> suppliers)
        {
            var latest = current.Project.Id == _projectId
                ? ForProject(current, suppliers).SingleOrDefault(draft => draft.SupplierId == SupplierId)
                : null;
            if (latest == null || !latest.HasValidAddress || latest.ToAddress != ToAddress ||
                !latest._quoteIds.SequenceEqual(_quoteIds) || latest.Body != Body)
                throw new InvalidOperationException("宛先または催促対象が変更されました。読み直してからもう一度確認してください。");
            return new MailRequest { ToAddress = ToAddress, Subject = Subject, Body = Body, IncludeSignature = true };
        }

        private static string DateText(DateTime value) => value.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
    }
}
