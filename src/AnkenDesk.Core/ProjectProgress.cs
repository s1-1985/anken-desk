using System;
using System.Collections.Generic;
using System.Linq;

namespace AnkenDesk.Core
{
    /// <summary>既存の品番別見積・回答記録から作る読取専用の親案件集計。タスク正本ではない。</summary>
    public sealed class ProjectProgress
    {
        public SalesProject Project { get; }
        public DateTime AsOf { get; }
        public IReadOnlyList<HomeRow> Quotes { get; }
        public IReadOnlyList<ProjectSupplierProgress> Details { get; }
        public IReadOnlyList<HomeRow> ReminderCandidates { get; }
        public int QuoteCount => Quotes.Count;
        public int Submitted => Quotes.Count(q => q.Anken.Status == AnkenStatus.Submitted);
        public int WithoutSupplier => Quotes.Count(q => q.Total == 0);
        public int Answered => Details.Count(d => d.Supplier?.IsAnswered == true);
        public int Declined => Details.Count(d => d.Supplier?.IsDeclined == true);
        public int Pending => Details.Count(d => d.Supplier?.IsPending == true);
        public int Unsent => Details.Count(d => d.Supplier?.IsPending == true && !d.Supplier.SentAt.HasValue);
        public int OverdueQuotes => Project.IsClosed ? 0 : Quotes.Count(q => q.NeedsAction && q.DaysToDue < 0);
        public int ReminderPairs => ReminderCandidates.Sum(q => q.RemindSupplierIds.Count);

        internal ProjectProgress(SalesProject project, IEnumerable<AnkenRecord> quotes,
            IReadOnlyDictionary<long, IReadOnlyList<AnkenSupplier>> suppliers, DateTime today)
        {
            Project = project;
            AsOf = today.Date;
            Quotes = Home.Build(quotes, suppliers, today);
            ReminderCandidates = project.IsClosed ? new List<HomeRow>() : Home.RemindCandidates(Quotes);
            var remind = ReminderCandidates.ToDictionary(q => q.Anken.Id, q => q.RemindSupplierIds);
            var details = new List<ProjectSupplierProgress>();
            foreach (var q in Quotes)
            {
                var list = suppliers[q.Anken.Id];
                if (list.Count == 0) details.Add(new ProjectSupplierProgress(q.Anken, null, false));
                foreach (var s in list)
                    details.Add(new ProjectSupplierProgress(q.Anken, s,
                        remind.TryGetValue(q.Anken.Id, out var ids) && ids.Contains(s.SupplierId)));
            }
            Details = details;
        }
    }

    /// <summary>1品番×1調達先。調達先未登録も消さず1行表示する。</summary>
    public sealed class ProjectSupplierProgress
    {
        public AnkenRecord Quote { get; }
        public AnkenSupplier? Supplier { get; }
        public bool CanRemind { get; }
        public string ClientName => Quote.ClientName;
        public string PartNumber => Quote.PartNumber;
        public string SupplierName => Supplier?.SupplierName ?? "（未登録）";
        public string QuoteStatus => Quote.Status;
        public DateTime ReplyDueDate => Quote.ReplyDueDate;
        public DateTime? SentAt => Supplier?.SentAt;
        public DateTime? ReceivedAt => Supplier?.ReceivedAt;
        public DateTime? PromisedDate => Supplier?.PromisedDate;
        public string Response => Supplier == null ? "調達先未登録" : Supplier.IsAnswered ? "回答受領済み" :
            Supplier.IsDeclined ? "辞退" : Supplier.IsConsidering ? "検討中" : "未回答";
        public string Request => Supplier == null ? "未登録" : Supplier.SentAt.HasValue ? "依頼済み" : "依頼日未記録";
        public string Reminder => CanRemind ? "催促候補" : "";

        internal ProjectSupplierProgress(AnkenRecord quote, AnkenSupplier? supplier, bool canRemind)
        { Quote = quote; Supplier = supplier; CanRemind = canRemind; }
    }
}
