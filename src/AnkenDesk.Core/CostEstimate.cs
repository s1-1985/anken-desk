using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;

namespace AnkenDesk.Core
{
    // EstiCompare（見積比較）から移植した原価内訳のデータ。
    // JSONの名前はEstiCompareの保存形式（types.ts）と同じにしてある。AIの項目は移植していない。
    // 「客提示用」の値と「実態値（actual…）」を持つ。実態値が空（null）なら客提示用の値を流用する。

    /// <summary>工程の計算方式（EstiCompareの calcMode）。</summary>
    public static class CostCalcModes
    {
        /// <summary>賃率÷出来高＋賃率×段取÷ロット。</summary>
        public const string Standard = "standard";

        /// <summary>完成品重量(kg)×kg単価。</summary>
        public const string Kg = "kg";

        /// <summary>一式金額÷ロット。</summary>
        public const string Lump = "lump";

        /// <summary>加工費/個を直接入力。</summary>
        public const string Direct = "direct";

        public static readonly IReadOnlyList<string> All = new[] { Standard, Kg, Lump, Direct };

        /// <summary>EstiCompareの画面の表示名。</summary>
        public static string Label(string mode)
        {
            switch (mode)
            {
                case Kg: return "kg単価";
                case Lump: return "一式";
                case Direct: return "直数字";
                default: return "加工費";
            }
        }

        /// <summary>次の方式（加工費→kg単価→一式→直数字→加工費）。</summary>
        public static string Next(string mode)
        {
            var i = Array.IndexOf(All.ToArray(), mode);
            return All[(i + 1) % All.Count];
        }
    }

    /// <summary>外掛け（markup）・内掛け（margin）。</summary>
    public static class MarginModes
    {
        /// <summary>外掛け：率は売価基準。売価 = 原価 ÷ (1 − 率)。</summary>
        public const string Markup = "markup";

        /// <summary>内掛け：率は原価基準。売価 = 原価 × (1 + 率)。</summary>
        public const string Margin = "margin";

        public static string Label(string mode) => mode == Margin ? "内掛け" : "外掛け";

        public static string Normalize(string? mode) => mode == Margin ? Margin : Markup;
    }

    [DataContract]
    public sealed class CostProcessRow
    {
        [DataMember(Name = "index", Order = 1)] public int Index { get; set; }
        [DataMember(Name = "processName", Order = 2)] public string ProcessName { get; set; } = "";
        [DataMember(Name = "workContent", Order = 3)] public string WorkContent { get; set; } = "";

        /// <summary>【客提示用】賃率（円/h）。</summary>
        [DataMember(Name = "hourlyRate", Order = 4)] public double HourlyRate { get; set; }

        /// <summary>【客提示用】総取扱時間・段取（h）。</summary>
        [DataMember(Name = "totalHours", Order = 5)] public double TotalHours { get; set; }

        /// <summary>【客提示用】出来高（個/h）。</summary>
        [DataMember(Name = "yieldPerHour", Order = 6)] public double YieldPerHour { get; set; }

        /// <summary>kg単価（円/kg）。calcMode=kg。</summary>
        [DataMember(Name = "kgPrice", Order = 7)] public double KgPrice { get; set; }

        /// <summary>後方互換（calcMode未設定のときだけ見る）。</summary>
        [DataMember(Name = "isDirectInput", Order = 8)] public bool IsDirectInput { get; set; }

        /// <summary>直接入力の加工費（円/個）。calcMode=direct。</summary>
        [DataMember(Name = "directProcessingCost", Order = 9)] public double DirectProcessingCost { get; set; }

        [DataMember(Name = "calcMode", Order = 10, EmitDefaultValue = false)] public string? CalcMode { get; set; }

        /// <summary>一式金額（円/lot）。calcMode=lump。</summary>
        [DataMember(Name = "lumpSumPrice", Order = 11, EmitDefaultValue = false)] public double? LumpSumPrice { get; set; }

        [DataMember(Name = "actualHourlyRate", Order = 12, EmitDefaultValue = false)] public double? ActualHourlyRate { get; set; }
        [DataMember(Name = "actualTotalHours", Order = 13, EmitDefaultValue = false)] public double? ActualTotalHours { get; set; }
        [DataMember(Name = "actualYieldPerHour", Order = 14, EmitDefaultValue = false)] public double? ActualYieldPerHour { get; set; }
        [DataMember(Name = "actualDirectProcessingCost", Order = 15, EmitDefaultValue = false)] public double? ActualDirectProcessingCost { get; set; }
        [DataMember(Name = "actualLumpSumPrice", Order = 16, EmitDefaultValue = false)] public double? ActualLumpSumPrice { get; set; }
        [DataMember(Name = "actualKgPrice", Order = 17, EmitDefaultValue = false)] public double? ActualKgPrice { get; set; }

        /// <summary>実態加工費/個（調達先の内訳不明な加工費）。0より大きければ、実態原価はこれを直接使う。</summary>
        [DataMember(Name = "actualProcessingCostPerUnit", Order = 18, EmitDefaultValue = false)] public double? ActualProcessingCostPerUnit { get; set; }

        /// <summary>変動理由メモ（客先説明用）。</summary>
        [DataMember(Name = "changeReason", Order = 19, EmitDefaultValue = false)] public string? ChangeReason { get; set; }

        /// <summary>ロック中の工程は、自動補正で数値を変えない。</summary>
        [DataMember(Name = "locked", Order = 20, EmitDefaultValue = false)] public bool Locked { get; set; }

        public bool HasName => (ProcessName ?? "").Trim().Length > 0;

        public CostProcessRow Clone() => (CostProcessRow)MemberwiseClone();

        public static CostProcessRow Blank(int index, string name = "") => new CostProcessRow { Index = index, ProcessName = name };
    }

    [DataContract]
    public sealed class CostMaterial
    {
        [DataMember(Name = "materialName", Order = 1)] public string MaterialName { get; set; } = "";

        /// <summary>材料投入量（g）。</summary>
        [DataMember(Name = "inputWeightG", Order = 2)] public double InputWeightG { get; set; }

        /// <summary>【客提示用】建値（円/kg）。</summary>
        [DataMember(Name = "basePricePerKg", Order = 3)] public double BasePricePerKg { get; set; }

        [DataMember(Name = "scrapWeightG", Order = 4)] public double ScrapWeightG { get; set; }
        [DataMember(Name = "scrapPricePerKg", Order = 5)] public double ScrapPricePerKg { get; set; }

        /// <summary>【実態値】仕入れ材料建値（円/kg）。</summary>
        [DataMember(Name = "actualBasePricePerKg", Order = 6, EmitDefaultValue = false)] public double? ActualBasePricePerKg { get; set; }

        [DataMember(Name = "changeReason", Order = 7, EmitDefaultValue = false)] public string? ChangeReason { get; set; }

        public CostMaterial Clone() => (CostMaterial)MemberwiseClone();
    }

    [DataContract]
    public sealed class CostLogistics
    {
        [DataMember(Name = "qtyPerBox", Order = 1)] public double QtyPerBox { get; set; } = 1;

        /// <summary>【客提示用】1箱の運賃。</summary>
        [DataMember(Name = "freightPerBox", Order = 2)] public double FreightPerBox { get; set; }

        [DataMember(Name = "actualFreightPerBox", Order = 3, EmitDefaultValue = false)] public double? ActualFreightPerBox { get; set; }

        /// <summary>【客提示用】送料/個の直接入力。0より大きければ箱の計算より優先。</summary>
        [DataMember(Name = "directShippingPerUnit", Order = 4, EmitDefaultValue = false)] public double? DirectShippingPerUnit { get; set; }

        [DataMember(Name = "originPrefecture", Order = 5)] public string OriginPrefecture { get; set; } = "";
        [DataMember(Name = "destinationPrefecture", Order = 6)] public string DestinationPrefecture { get; set; } = "";

        public CostLogistics Clone() => (CostLogistics)MemberwiseClone();
    }

    [DataContract]
    public sealed class CostAdjustments
    {
        /// <summary>【社内ルール】目標の利益率・外掛け（%）。</summary>
        [DataMember(Name = "targetProfitRate", Order = 1)] public double TargetProfitRate { get; set; }

        /// <summary>【社内ルール】下限の利益率・外掛け（%）。</summary>
        [DataMember(Name = "minProfitRate", Order = 2, EmitDefaultValue = false)] public double? MinProfitRate { get; set; }

        /// <summary>利管費率の上限（自動補正で参照）。</summary>
        [DataMember(Name = "maxProfitRate", Order = 3, EmitDefaultValue = false)] public double? MaxProfitRate { get; set; }

        /// <summary>【客先ルール】客提示用利益率・内掛け（%）。</summary>
        [DataMember(Name = "targetProfitMarginOff", Order = 4)] public double TargetProfitMarginOff { get; set; }

        /// <summary>目標単価・決定売価（円）。</summary>
        [DataMember(Name = "targetUnitPrice", Order = 5)] public double TargetUnitPrice { get; set; }

        [DataMember(Name = "targetPriceLocked", Order = 6, EmitDefaultValue = false)] public bool TargetPriceLocked { get; set; }

        /// <summary>実際の仕入単価（円）。</summary>
        [DataMember(Name = "actualPurchasePrice", Order = 7)] public double ActualPurchasePrice { get; set; }

        /// <summary>利管費率（%）。</summary>
        [DataMember(Name = "sgaRatePercent", Order = 8)] public double SgaRatePercent { get; set; }

        [DataMember(Name = "sgaCalcMode", Order = 9, EmitDefaultValue = false)] public string? SgaCalcMode { get; set; }

        /// <summary>利管費固定調整（円）。</summary>
        [DataMember(Name = "sgaFixedAdjustment", Order = 10)] public double SgaFixedAdjustment { get; set; }

        /// <summary>調整（円）。</summary>
        [DataMember(Name = "otherAdjustment", Order = 11)] public double OtherAdjustment { get; set; }

        /// <summary>型費など（単価に含めない。後方互換）。</summary>
        [DataMember(Name = "toolingCost", Order = 12)] public double ToolingCost { get; set; }

        public string Mode => MarginModes.Normalize(SgaCalcMode);

        public CostAdjustments Clone() => (CostAdjustments)MemberwiseClone();
    }

    /// <summary>1品番の原価内訳（EstiCompareの DetailedEstimate）。</summary>
    [DataContract]
    public sealed class CostEstimate
    {
        [DataMember(Name = "partNumber", Order = 1)] public string PartNumber { get; set; } = "";
        [DataMember(Name = "partName", Order = 2, EmitDefaultValue = false)] public string? PartName { get; set; } = "";

        /// <summary>見積基準数（ロット）。</summary>
        [DataMember(Name = "baseLotSize", Order = 3)] public double BaseLotSize { get; set; } = 100;

        [DataMember(Name = "lotUnit", Order = 4)] public string LotUnit { get; set; } = "個";

        /// <summary>完成品重量（g）。</summary>
        [DataMember(Name = "finishedWeightG", Order = 5)] public double FinishedWeightG { get; set; }

        [DataMember(Name = "material", Order = 6)] public CostMaterial Material { get; set; } = new CostMaterial();
        [DataMember(Name = "processes", Order = 7)] public List<CostProcessRow> Processes { get; set; } = new List<CostProcessRow>();
        [DataMember(Name = "logistics", Order = 8)] public CostLogistics Logistics { get; set; } = new CostLogistics();
        [DataMember(Name = "adjustments", Order = 9)] public CostAdjustments Adjustments { get; set; } = new CostAdjustments();
        [DataMember(Name = "date", Order = 10)] public string Date { get; set; } = "";

        public CostEstimate Clone()
        {
            var copy = (CostEstimate)MemberwiseClone();
            copy.Material = (Material ?? new CostMaterial()).Clone();
            copy.Processes = (Processes ?? new List<CostProcessRow>()).Select(p => p.Clone()).ToList();
            copy.Logistics = (Logistics ?? new CostLogistics()).Clone();
            copy.Adjustments = (Adjustments ?? new CostAdjustments()).Clone();
            return copy;
        }

        /// <summary>白紙の見積（EstiCompareの createEmptyEstimate と同じ初期値：ロット100、工程5行、利管費率0%）。</summary>
        public static CostEstimate CreateEmpty(DateTime today)
        {
            var e = new CostEstimate
            {
                BaseLotSize = 100,
                LotUnit = "個",
                Date = today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            };
            for (var i = 1; i <= 5; i++) e.Processes.Add(CostProcessRow.Blank(i));
            return e;
        }

        /// <summary>何か入力があるか（EstiCompareの hasData：品番・工程名・建値のどれか）。</summary>
        public bool HasData => (PartNumber ?? "").Trim().Length > 0 || Processes.Any(p => p.HasName) || Material.BasePricePerKg > 0;

        /// <summary>次の工程の番号（最大＋1）。</summary>
        public int NextProcessIndex => Processes.Count > 0 ? Processes.Max(p => p.Index) + 1 : 1;
    }

    /// <summary>複数Lot見積の、工程ごとのLot別の単価。</summary>
    [DataContract]
    public sealed class CostPatternRate
    {
        [DataMember(Name = "hourlyRate", Order = 1, EmitDefaultValue = false)] public double? HourlyRate { get; set; }
        [DataMember(Name = "kgPrice", Order = 2, EmitDefaultValue = false)] public double? KgPrice { get; set; }
        [DataMember(Name = "lumpSumPrice", Order = 3, EmitDefaultValue = false)] public double? LumpSumPrice { get; set; }
        [DataMember(Name = "directProcessingCost", Order = 4, EmitDefaultValue = false)] public double? DirectProcessingCost { get; set; }

        public CostPatternRate Clone() => (CostPatternRate)MemberwiseClone();
    }

    /// <summary>複数Lot見積の1つのLot（EstiCompareの QuantityPattern）。出来高・段取・材料はベース共通。</summary>
    [DataContract]
    public sealed class CostLotPattern
    {
        [DataMember(Name = "id", Order = 1)] public string Id { get; set; } = "";
        [DataMember(Name = "label", Order = 2)] public string Label { get; set; } = "";
        [DataMember(Name = "baseLotSize", Order = 3)] public double BaseLotSize { get; set; }
        [DataMember(Name = "lotUnit", Order = 4)] public string LotUnit { get; set; } = "個";
        [DataMember(Name = "targetUnitPrice", Order = 5)] public double TargetUnitPrice { get; set; }
        [DataMember(Name = "targetPriceLocked", Order = 6, EmitDefaultValue = false)] public bool TargetPriceLocked { get; set; }
        [DataMember(Name = "sgaRatePercent", Order = 7)] public double SgaRatePercent { get; set; }
        [DataMember(Name = "sgaCalcMode", Order = 8, EmitDefaultValue = false)] public string? SgaCalcMode { get; set; }
        [DataMember(Name = "sgaFixedAdjustment", Order = 9)] public double SgaFixedAdjustment { get; set; }
        [DataMember(Name = "otherAdjustment", Order = 10)] public double OtherAdjustment { get; set; }

        /// <summary>工程の番号（1始まり）→ そのLotの単価。</summary>
        public Dictionary<int, CostPatternRate> ProcessRates { get; set; } = new Dictionary<int, CostPatternRate>();

        /// <summary>
        /// JSONの "processRates"（{"1":{...}} の形）。保存・読み込みは文字列のキーで行う。
        /// 数値キーの辞書を直接書き出すと、実行環境によっては例外になるため（Monoで確認）。数字でないキーは読み飛ばす。
        /// </summary>
        [DataMember(Name = "processRates", Order = 11)]
        private Dictionary<string, CostPatternRate> ProcessRatesJson
        {
            get => (ProcessRates ?? new Dictionary<int, CostPatternRate>())
                .Where(kv => kv.Value != null)
                .ToDictionary(kv => kv.Key.ToString(CultureInfo.InvariantCulture), kv => kv.Value);
            set
            {
                var rates = new Dictionary<int, CostPatternRate>();
                foreach (var kv in value ?? new Dictionary<string, CostPatternRate>())
                {
                    if (kv.Value != null && int.TryParse(kv.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index)) rates[index] = kv.Value;
                }

                ProcessRates = rates;
            }
        }

        /// <summary>このLotの1箱の運賃（未設定はベースを流用）。</summary>
        [DataMember(Name = "freightPerBox", Order = 12, EmitDefaultValue = false)] public double? FreightPerBox { get; set; }

        /// <summary>このLotの仕入実費（未設定はベースを流用）。</summary>
        [DataMember(Name = "actualPurchasePrice", Order = 13, EmitDefaultValue = false)] public double? ActualPurchasePrice { get; set; }

        [DataMember(Name = "notes", Order = 14, EmitDefaultValue = false)] public string? Notes { get; set; }

        public CostLotPattern Clone()
        {
            var copy = (CostLotPattern)MemberwiseClone();
            copy.ProcessRates = (ProcessRates ?? new Dictionary<int, CostPatternRate>()).ToDictionary(kv => kv.Key, kv => kv.Value.Clone());
            return copy;
        }
    }

    /// <summary>複数品番同時比較の1品番（EstiCompareの BatchPart）。</summary>
    [DataContract]
    public sealed class CostBatchPart
    {
        [DataMember(Name = "id", Order = 1)] public string Id { get; set; } = "";
        [DataMember(Name = "estimate", Order = 2)] public CostEstimate Estimate { get; set; } = new CostEstimate();

        /// <summary>旧単価（改定率の基準。任意）。</summary>
        [DataMember(Name = "oldUnitPrice", Order = 3, EmitDefaultValue = false)] public double? OldUnitPrice { get; set; }

        [DataMember(Name = "sourceScenarioId", Order = 4, EmitDefaultValue = false)] public string? SourceScenarioId { get; set; }

        public CostBatchPart Clone()
        {
            var copy = (CostBatchPart)MemberwiseClone();
            copy.Estimate = Estimate.Clone();
            return copy;
        }
    }
}
