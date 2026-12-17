using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace AnkenDesk.Core
{
    [DataContract]
    public sealed class PromptPreset
    {
        [DataMember(IsRequired = true)] public Guid Id { get; internal set; }
        [DataMember(IsRequired = true)] public int Revision { get; internal set; }
        [DataMember(IsRequired = true)] public string Name { get; internal set; } = "";
        [DataMember(IsRequired = true)] public string Text { get; internal set; } = "";
        public bool IsBuiltIn => Id == Guid.Empty;

        public static IReadOnlyList<PromptPreset> BuiltIns { get; } = Array.AsReadOnly(new[]
        {
            new PromptPreset { Name = "案件の整理", Text = "参考情報から、現在の状況、確定事項、未確認事項、次に確認すべきことを整理してください。期限や約束があれば、出典とともに示してください。" },
            new PromptPreset { Name = "返信の下書き", Text = "参考情報をもとに、相手に返すメールの件名と本文の案を作ってください。返答に必要な情報が不足していれば、本文の案とは別に確認事項を示してください。" },
            new PromptPreset { Name = "価格改定の説明", Text = "参考情報をもとに、価格が変わった要因と、各要因を裏づける資料を整理してください。金額や配分が確認できない箇所は仮定として明記し、客先向け説明の草案を作ってください。" },
        });
    }

    public sealed partial class AnkenDb
    {
        private const string PromptPresetsKey = "manual_ai_prompt_presets_v1";
        public const int MaxPromptPresetNameLength = 80;
        public const int MaxPromptPresets = 100;

        public IReadOnlyList<PromptPreset> ListPromptPresets() => ReadPromptPresets(GetSetting(PromptPresetsKey))
            .OrderBy(preset => preset.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        public PromptPreset SavePromptPreset(string name, string text, PromptPreset? original = null)
        {
            name = (name ?? "").Trim();
            if (!ValidPromptPreset(name, text)) throw new ArgumentException(
                "名前は1～80文字の1行、定型文は空欄を除く32000文字以内で入力してください。");
            return ChangePromptPresets(presets =>
            {
                var index = original == null ? -1 : CurrentPromptPresetIndex(presets, original);
                if (index == -1 && presets.Count >= MaxPromptPresets)
                    throw new InvalidOperationException("登録できる定型文は" + MaxPromptPresets + "件までです。");
                if (presets.Any(p => p.Id != original?.Id && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException("同じ名前の定型文が登録されています。");
                var preset = new PromptPreset
                {
                    Id = original?.Id ?? Guid.NewGuid(),
                    Revision = checked((original?.Revision ?? 0) + 1),
                    Name = name,
                    Text = text,
                };
                if (index == -1) presets.Add(preset);
                else presets[index] = preset;
                return preset;
            });
        }

        public void DeletePromptPreset(PromptPreset original)
        {
            ChangePromptPresets(presets =>
            {
                presets.RemoveAt(CurrentPromptPresetIndex(presets, original));
                return true;
            });
        }

        private static int CurrentPromptPresetIndex(List<PromptPreset> presets, PromptPreset original)
        {
            if (original.IsBuiltIn) throw new InvalidOperationException("標準の定型文は変更できません。");
            var index = presets.FindIndex(preset => preset.Id == original.Id);
            if (index < 0 || presets[index].Revision != original.Revision)
                throw new InvalidOperationException("定型文が変更されています。定型文の画面を開き直してから操作してください。");
            return index;
        }

        private T ChangePromptPresets<T>(Func<List<PromptPreset>, T> change)
        {
            using (var conn = Open())
            using (var tx = conn.BeginTransaction(deferred: false))
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "SELECT value FROM settings WHERE key=$key";
                cmd.Parameters.AddWithValue("$key", PromptPresetsKey);
                var presets = ReadPromptPresets(cmd.ExecuteScalar() as string);
                var result = change(presets);
                using (var stream = new MemoryStream())
                {
                    new DataContractJsonSerializer(typeof(List<PromptPreset>)).WriteObject(stream, presets);
                    cmd.Parameters.AddWithValue("$value", Encoding.UTF8.GetString(stream.ToArray()));
                }
                cmd.CommandText = "INSERT INTO settings (key, value) VALUES ($key, $value) "
                    + "ON CONFLICT(key) DO UPDATE SET value=excluded.value";
                cmd.ExecuteNonQuery();
                tx.Commit();
                return result;
            }
        }

        private static List<PromptPreset> ReadPromptPresets(string? json)
        {
            if (json == null) return new List<PromptPreset>();
            // JSONのUnicodeエスケープとメタデータを含む上限。
            if (json.Length > 6 * MaxPromptPresets * (ManualAiExchange.MaxTextLength + MaxPromptPresetNameLength + 100))
                throw new InvalidDataException("定型文の設定が大きすぎます。");
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                var entries = new DataContractJsonSerializer(typeof(List<PromptPreset>)).ReadObject(stream) as List<PromptPreset>;
                if (entries == null || entries.Count > MaxPromptPresets ||
                    entries.Any(p => p == null || p.IsBuiltIn || p.Revision < 1 || !ValidPromptPreset(p.Name, p.Text)) ||
                    entries.Select(p => p.Id).Distinct().Count() != entries.Count ||
                    entries.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != entries.Count)
                    throw new InvalidDataException("定型文の設定が不正です。");
                return entries;
            }
        }

        private static bool ValidPromptPreset(string name, string text) =>
            !string.IsNullOrWhiteSpace(name) && name.Length <= MaxPromptPresetNameLength && !name.Any(char.IsControl) &&
            !string.IsNullOrWhiteSpace(text) && text.Length <= ManualAiExchange.MaxTextLength;
    }
}
