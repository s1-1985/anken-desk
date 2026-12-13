using System;
using System.Collections.Generic;
using System.Linq;

namespace AnkenDesk.Core
{
    /// <summary>品番取込の取込元1件（EstiCompareの ImportSource）。</summary>
    public sealed class CostImportSource
    {
        /// <summary>取込元のまとまり（例：「新旧比較（保存）」）。</summary>
        public string Group { get; set; } = "";

        /// <summary>品番（無ければ「(品番未設定)」など）。</summary>
        public string Label { get; set; } = "";

        /// <summary>保存名・品名など。</summary>
        public string SubLabel { get; set; } = "";

        /// <summary>取り込む見積（呼び出し側で書き換えないよう、渡すたびに複製する）。</summary>
        public CostEstimate Estimate { get; set; } = new CostEstimate();

        /// <summary>旧単価（複数品番に取り込むときの改定率の基準。任意）。</summary>
        public double? OldUnitPrice { get; set; }

        /// <summary>元の保存データ（保存データから取り込んだとき）。</summary>
        public Guid? SourceScenarioId { get; set; }

        public string DisplayText => Group + "：" + Label + (SubLabel.Length > 0 ? "　" + SubLabel : "");
    }

    /// <summary>
    /// 機能間の品番取込（EstiCompareの「相互補完」）。取込元は、保存してある新旧比較・複数Lot・複数品番。
    /// 複数Lotには自分以外（新旧比較・複数品番）を、複数品番には自分以外（新旧比較・複数Lot）を出す。
    /// </summary>
    public static class CostImport
    {
        public const string GroupCompare = "新旧比較（保存）";
        public const string GroupMultiLot = "複数Lot（保存）";
        public const string GroupBatch = "複数品番（保存）";

        /// <summary>取込先の種類に対して、保存データから取込元を並べる。壊れた保存データと、中身の無い見積は出さない。</summary>
        public static IReadOnlyList<CostImportSource> SourcesFor(string targetKind, IEnumerable<CostScenario> scenarios)
        {
            var list = new List<CostImportSource>();
            var ordered = scenarios.Where(s => s != null && !s.IsDamaged).ToList();

            foreach (var s in ordered.Where(s => s.Kind == CostScenarioKinds.Compare))
            {
                var d = s.Data;
                if (d.NewEstimate != null && d.NewEstimate.HasData)
                {
                    var oldTotal = d.OldEstimate != null ? CostCalculator.Calculate(d.OldEstimate).GrandTotalUnitPrice : 0;
                    list.Add(new CostImportSource
                    {
                        Group = GroupCompare,
                        Label = LabelOf(d.NewEstimate),
                        SubLabel = s.Name + " / 新単価",
                        Estimate = d.NewEstimate,
                        OldUnitPrice = oldTotal > 0 ? oldTotal : (double?)null,
                        SourceScenarioId = s.Id,
                    });
                }
                if (d.OldEstimate != null && d.OldEstimate.HasData)
                {
                    list.Add(new CostImportSource
                    {
                        Group = GroupCompare,
                        Label = LabelOf(d.OldEstimate),
                        SubLabel = s.Name + " / 旧単価",
                        Estimate = d.OldEstimate,
                        SourceScenarioId = s.Id,
                    });
                }
            }

            if (targetKind != CostScenarioKinds.Batch)
            {
                foreach (var s in ordered.Where(s => s.Kind == CostScenarioKinds.Batch))
                {
                    var parts = s.Data.BatchParts ?? new List<CostBatchPart>();
                    for (var i = 0; i < parts.Count; i++)
                    {
                        var e = parts[i].Estimate;
                        if (e == null || !e.HasData) continue;
                        list.Add(new CostImportSource
                        {
                            Group = GroupBatch,
                            Label = string.IsNullOrWhiteSpace(e.PartNumber) ? "品番" + (i + 1) : e.PartNumber.Trim(),
                            SubLabel = s.Name + (string.IsNullOrWhiteSpace(e.PartName) ? "" : " / " + e.PartName!.Trim()),
                            Estimate = e,
                            OldUnitPrice = parts[i].OldUnitPrice,
                            SourceScenarioId = s.Id,
                        });
                    }
                }
            }

            if (targetKind != CostScenarioKinds.MultiLot)
            {
                foreach (var s in ordered.Where(s => s.Kind == CostScenarioKinds.MultiLot))
                {
                    var b = s.Data.MultiPatternBase;
                    if (b == null || !b.HasData) continue;
                    list.Add(new CostImportSource
                    {
                        Group = GroupMultiLot,
                        Label = LabelOf(b),
                        SubLabel = s.Name + " / 複数Lotベース",
                        Estimate = b,
                        SourceScenarioId = s.Id,
                    });
                }
            }
            return list;
        }

        private static string LabelOf(CostEstimate e) => string.IsNullOrWhiteSpace(e.PartNumber) ? "(品番未設定)" : e.PartNumber.Trim();
    }
}
