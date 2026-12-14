using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace AnkenDesk.Core
{
    /// <summary>保存データの種類（EstiCompareの ScenarioKind）。</summary>
    public static class CostScenarioKinds
    {
        /// <summary>新旧比較。</summary>
        public const string Compare = "compare";

        /// <summary>複数Lot見積。</summary>
        public const string MultiLot = "multilot";

        /// <summary>複数品番同時比較。</summary>
        public const string Batch = "batch";

        public static readonly IReadOnlyList<string> All = new[] { Compare, MultiLot, Batch };

        public static string Label(string kind) =>
            kind == MultiLot ? "複数Lot見積" : kind == Batch ? "複数品番同時比較" : "新旧比較";

        public static bool IsValid(string? kind) => kind != null && All.Contains(kind);
    }

    /// <summary>保存データの中身。項目名はEstiCompareの Scenario と同じ（AIの結果は持たない）。</summary>
    [DataContract]
    public sealed class CostScenarioData
    {
        [DataMember(Name = "oldEstimate", Order = 1, EmitDefaultValue = false)] public CostEstimate? OldEstimate { get; set; }
        [DataMember(Name = "newEstimate", Order = 2, EmitDefaultValue = false)] public CostEstimate? NewEstimate { get; set; }
        [DataMember(Name = "multiPatternBase", Order = 3, EmitDefaultValue = false)] public CostEstimate? MultiPatternBase { get; set; }
        [DataMember(Name = "quantityPatterns", Order = 4, EmitDefaultValue = false)] public List<CostLotPattern>? QuantityPatterns { get; set; }
        [DataMember(Name = "batchParts", Order = 5, EmitDefaultValue = false)] public List<CostBatchPart>? BatchParts { get; set; }

        /// <summary>複数品番のサプライヤーグループ名（任意）。</summary>
        [DataMember(Name = "supplierGroup", Order = 6, EmitDefaultValue = false)] public string? SupplierGroup { get; set; }

        public static CostScenarioData ForCompare(CostEstimate oldEstimate, CostEstimate newEstimate) =>
            new CostScenarioData { OldEstimate = oldEstimate.Clone(), NewEstimate = newEstimate.Clone() };

        public static CostScenarioData ForMultiLot(CostEstimate baseEstimate, IEnumerable<CostLotPattern> patterns) =>
            new CostScenarioData { MultiPatternBase = baseEstimate.Clone(), QuantityPatterns = patterns.Select(p => p.Clone()).ToList() };

        public static CostScenarioData ForBatch(IEnumerable<CostBatchPart> parts, string? supplierGroup) =>
            new CostScenarioData { BatchParts = parts.Select(p => p.Clone()).ToList(), SupplierGroup = supplierGroup };

        /// <summary>種類ごとに必要なものがそろっているかを確かめ、欠けた項目を補う。</summary>
        public CostScenarioData Normalize(string kind)
        {
            if (kind == CostScenarioKinds.Compare)
            {
                if (OldEstimate == null || NewEstimate == null) throw new InvalidOperationException("新旧比較には旧単価と新単価の両方が必要です。");
                CostJson.Normalize(OldEstimate);
                CostJson.Normalize(NewEstimate);
            }
            else if (kind == CostScenarioKinds.MultiLot)
            {
                if (MultiPatternBase == null) throw new InvalidOperationException("複数Lot見積のベースがありません。");
                CostJson.Normalize(MultiPatternBase);
                QuantityPatterns = (QuantityPatterns ?? new List<CostLotPattern>()).Where(p => p != null).ToList();
                if (QuantityPatterns.Count == 0) throw new InvalidOperationException("保存するLotがありません。先にLotを追加してください。");
                if (QuantityPatterns.Count > CostMultiLot.MaxPatterns) throw new InvalidOperationException("Lotは" + CostMultiLot.MaxPatterns + "件までです。");
                foreach (var p in QuantityPatterns)
                {
                    p.Id ??= "";
                    p.Label ??= "";
                    p.LotUnit ??= "個";
                    p.ProcessRates ??= new Dictionary<int, CostPatternRate>();
                }
            }
            else if (kind == CostScenarioKinds.Batch)
            {
                BatchParts = (BatchParts ?? new List<CostBatchPart>()).Where(p => p != null).ToList();
                if (BatchParts.Count == 0) throw new InvalidOperationException("保存する品番がありません。先に品番を追加してください。");
                if (BatchParts.Count > CostBatch.MaxParts) throw new InvalidOperationException("品番は" + CostBatch.MaxParts + "件までです。");
                foreach (var p in BatchParts)
                {
                    p.Id ??= "";
                    p.Estimate = CostJson.Normalize(p.Estimate ?? CostEstimate.CreateEmpty(DateTime.Today));
                }
            }
            else throw new InvalidOperationException("保存データの種類が不正です。");
            return this;
        }

        /// <summary>一覧に出す品番（新旧比較は新単価、無ければ旧単価。複数Lotはベース。複数品番は最初に品番のあるもの）。</summary>
        public string PartNumberFor(string kind)
        {
            string? pn = null;
            if (kind == CostScenarioKinds.Compare) pn = NonEmpty(NewEstimate?.PartNumber) ?? NonEmpty(OldEstimate?.PartNumber);
            else if (kind == CostScenarioKinds.MultiLot) pn = NonEmpty(MultiPatternBase?.PartNumber);
            else if (kind == CostScenarioKinds.Batch) pn = BatchParts?.Select(p => NonEmpty(p.Estimate?.PartNumber)).FirstOrDefault(x => x != null);
            return pn ?? "";
        }

        /// <summary>一覧の補足（EstiCompareの subInfo）。</summary>
        public string SubInfo(string kind)
        {
            if (kind == CostScenarioKinds.MultiLot) return (QuantityPatterns?.Count ?? 0) + "Lot";
            if (kind == CostScenarioKinds.Batch)
                return (BatchParts?.Count ?? 0) + "品番" + (string.IsNullOrWhiteSpace(SupplierGroup) ? "" : " / " + SupplierGroup!.Trim());
            return NonEmpty(NewEstimate?.PartName) ?? "";
        }

        /// <summary>検索語が名前以外のどこかに含まれるか（品番・品名）。</summary>
        public IEnumerable<string> SearchTexts()
        {
            foreach (var e in new[] { NewEstimate, OldEstimate, MultiPatternBase })
            {
                if (e == null) continue;
                yield return e.PartNumber ?? "";
                yield return e.PartName ?? "";
            }
            foreach (var p in BatchParts ?? new List<CostBatchPart>())
            {
                yield return p.Estimate?.PartNumber ?? "";
                yield return p.Estimate?.PartName ?? "";
            }
            yield return SupplierGroup ?? "";
        }

        private static string? NonEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s!.Trim();
    }

    /// <summary>保存した原価内訳（EstiCompareの「マイシナリオ」の1件）。</summary>
    public sealed class CostScenario
    {
        public Guid Id { get; set; }
        public string Kind { get; set; } = CostScenarioKinds.Compare;
        public string Name { get; set; } = "";
        public string Notes { get; set; } = "";

        /// <summary>一覧・検索用の品番（保存時に中身から決める）。</summary>
        public string PartNumber { get; set; } = "";

        /// <summary>関連付けた営業案件（任意）。</summary>
        public Guid? ProjectId { get; set; }

        /// <summary>関連付けた見積（品番の案件、任意）。</summary>
        public long? AnkenId { get; set; }

        public CostScenarioData Data { get; set; } = new CostScenarioData();

        /// <summary>保存データのJSONが読めなかった（開けない。削除はできる）。</summary>
        public bool IsDamaged { get; set; }

        /// <summary>その種類の画面で開ける中身があるか（壊れていない、かつ種類に必要なデータがある）。</summary>
        public bool CanOpen => !IsDamaged && (Kind == CostScenarioKinds.Compare ? Data.OldEstimate != null && Data.NewEstimate != null
            : Kind == CostScenarioKinds.MultiLot ? Data.MultiPatternBase != null
            : Kind == CostScenarioKinds.Batch && Data.BatchParts != null);

        public long Revision { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }

        /// <summary>名前・品番・品名・グループ名に、検索語（大文字小文字を区別しない）が含まれるか。空なら true。</summary>
        public bool Matches(string? query)
        {
            var q = (query ?? "").Trim();
            if (q.Length == 0) return true;
            return Contains(Name, q) || Contains(PartNumber, q) || Data.SearchTexts().Any(t => Contains(t, q));
        }

        private static bool Contains(string text, string q) => (text ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
