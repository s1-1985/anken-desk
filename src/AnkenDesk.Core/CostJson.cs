using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;

namespace AnkenDesk.Core
{
    /// <summary>原価内訳のJSON（EstiCompareの保存形式と同じ項目名）。Lot別単価は {"1":{...}} の形。</summary>
    public static class CostJson
    {
        /// <summary>読み込むJSONの上限（文字数）。</summary>
        public const int MaximumLength = 4 * 1024 * 1024;

        private static DataContractJsonSerializer Serializer<T>() => new DataContractJsonSerializer(typeof(T), new DataContractJsonSerializerSettings
        {
            UseSimpleDictionaryFormat = true,
            MaxItemsInObjectGraph = 200000,
        });

        public static string Serialize<T>(T value)
        {
            using (var stream = new MemoryStream())
            {
                Serializer<T>().WriteObject(stream, value);
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        public static T Deserialize<T>(string json) where T : class
        {
            if (json == null) throw new ArgumentNullException(nameof(json));
            if (json.Length > MaximumLength) throw new InvalidDataException("JSONが大きすぎます。");
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                var value = Serializer<T>().ReadObject(stream) as T;
                if (value == null) throw new InvalidDataException("JSONを読み込めませんでした。");
                return value;
            }
        }

        /// <summary>JSONから読んだ見積の欠けた項目（null）を補う。</summary>
        public static CostEstimate Normalize(CostEstimate est)
        {
            est.PartNumber ??= "";
            est.LotUnit ??= "個";
            est.Date ??= "";
            est.Material ??= new CostMaterial();
            est.Material.MaterialName ??= "";
            est.Processes ??= new System.Collections.Generic.List<CostProcessRow>();
            est.Processes.RemoveAll(p => p == null);
            foreach (var p in est.Processes)
            {
                p.ProcessName ??= "";
                p.WorkContent ??= "";
            }
            est.Logistics ??= new CostLogistics();
            est.Logistics.OriginPrefecture ??= "";
            est.Logistics.DestinationPrefecture ??= "";
            est.Adjustments ??= new CostAdjustments();
            return est;
        }
    }
}
