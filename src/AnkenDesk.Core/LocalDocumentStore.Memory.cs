using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace AnkenDesk.Core
{
    public sealed partial class LocalDocumentStore
    {
        public static IReadOnlyList<string> MemoryKinds { get; } = Array.AsReadOnly(new[] { "事実", "相手希望", "正式合意", "個人見解", "推測", "判断・戦略", "未解決事項", "教訓" });
        public static IReadOnlyList<string> MemoryStates { get; } = Array.AsReadOnly(new[] { "未確認", "暫定", "確定", "撤回", "失効" });

        public IReadOnlyList<ProjectMemoryEntry> ListProjectMemory(Guid projectId, bool history = false)
        {
            using (_files.Lock())
            {
                var entries = ReadProjectMemory(projectId.ToString("N"));
                return history ? entries : entries.GroupBy(e => e.Id).Select(g => g.Last()).OrderByDescending(e => e.OccurredOn, StringComparer.Ordinal).ThenBy(e => e.Id).ToList();
            }
        }
        public MemoryWriteResult SaveProjectMemory(SalesProject project, ProjectMemoryEntry input, long expectedRevision, bool userConfirmed, DateTimeOffset now)
        {
            if (!userConfirmed) throw new InvalidOperationException("記憶の保存には本人の確認が必要です。");
            if (input == null) throw new ArgumentNullException(nameof(input));
            if (project == null || project.Id == Guid.Empty) throw new ArgumentException("保存済みの営業案件を指定してください。");
            var entry = new ProjectMemoryEntry { Id = input.Id, ProjectId = project.Id.ToString("N"), Title = input.Title?.Trim() ?? "",
                Kind = input.Kind, State = input.State, Content = input.Content, Reason = input.Reason?.Trim() ?? "", EvidenceNote = input.EvidenceNote?.Trim() ?? "",
                OccurredOn = input.OccurredOn, ValidUntil = input.ValidUntil, SourceReceiptIds = input.SourceReceiptIds?.ToList()!,
                ConflictingItemId = input.ConflictingItemId, UserConfirmed = true, DecisionSource = CopyDecisionSource(input.DecisionSource) };
            RequireGuid(entry.Id);
            if (!string.IsNullOrEmpty(input.ProjectId) && input.ProjectId != entry.ProjectId) throw new InvalidDataException("別案件の記憶をそのまま保存できません。");
            using (_files.Lock())
            {
                var entries = ReadProjectMemory(entry.ProjectId); var previous = entries.LastOrDefault(e => e.Id == entry.Id);
                if (previous?.DecisionSource != null)
                {
                    if (entry.DecisionSource != null && !SameDecisionSource(previous.DecisionSource, entry.DecisionSource))
                        throw new InvalidOperationException("保存済み記憶の相談判断参照は付け替えできません。");
                    entry.DecisionSource = CopyDecisionSource(previous.DecisionSource);
                }
                else if (previous != null && entry.DecisionSource != null) throw new InvalidOperationException("既存記憶に別の判断参照を追加できません。新規下書きを使ってください。");
                if (expectedRevision < 0 || (previous?.Revision ?? 0) != expectedRevision) throw new InvalidOperationException("記憶が更新されています。読み直してから保存してください。");
                if (entries.Count >= 1000 || (previous == null && entries.Select(e => e.Id).Distinct().Count() >= 200)) throw new InvalidDataException("案件記憶の保存上限です。");
                entry.EventId = Guid.NewGuid().ToString("N"); entry.Sequence = entries.Count + 1; entry.Revision = expectedRevision + 1;
                entry.RecordedAt = now.ToString("O", CultureInfo.InvariantCulture);
                if (entry.ConflictingItemId != null && entry.ConflictingItemId.Length > 0)
                {
                    var conflicting = entries.LastOrDefault(e => e.Id == entry.ConflictingItemId && (input.ConflictingRevision == 0 || e.Revision == input.ConflictingRevision)) ?? throw new InvalidDataException("同じ案件の既存記憶から矛盾候補を選んでください。");
                    entry.ConflictingRevision = conflicting.Revision;
                }
                ValidateMemory(entry);
                ValidateMemoryDecisionReference(entry, previous == null);
                var assignments = CurrentAssignments(ReadAssignments()).Where(a => a.ProjectId == entry.ProjectId && a.Active).Select(a => a.ReceiptId).ToList();
                foreach (var source in entry.SourceReceiptIds)
                {
                    if (!assignments.Contains(source) && !(previous?.SourceReceiptIds.Contains(source) ?? false))
                        throw new InvalidDataException("新しく根拠にする資料は、この営業案件へ先に関連付けてください。");
                    VerifyObject(ReadReceipt(source));
                }
                var manifest = EnsureProject(project);
                _files.MakeDirectory("記憶記録"); _files.MakeDirectory("記憶記録/" + entry.ProjectId);
                _files.WriteNew("記憶記録/" + entry.ProjectId + "/" + MemoryFileName(entry), entry);
                entries.Add(entry);
                var result = new MemoryWriteResult { Entry = entry };
                try { RebuildProjectMemoryViews(manifest, entries, now); }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
                { result.ViewError = "記憶の履歴は保存済み。MDの更新を保留しました。" + ex.Message; }
                return result;
            }
        }
        /// <summary>選択した記憶1件の最新版だけを手動相談用に整える。添付本文や他の記憶は含めない。</summary>
        public string ProjectMemoryConsultationContext(Guid projectId, string itemId, DateTimeOffset at)
        {
            RequireGuid(itemId);
            using (_files.Lock())
            {
                var id = projectId.ToString("N");
                var entry = ReadProjectMemory(id).LastOrDefault(e => e.Id == itemId) ?? throw new InvalidOperationException("選択された記憶がありません。");
                ValidateMemoryDecisionReference(entry, false);
                var project = ReadProject("案件索引/" + id + ".json");
                var text = new StringBuilder("案件記憶1件の選択資料。案件全体の記録ではない。撤回/期限切れ/暫定を現在の合意とみなさない。\n案件: " + project.InitialName
                    + "\n記憶ID: " + entry.Id + " / 版: " + entry.Revision.ToString(CultureInfo.InvariantCulture)
                    + "\n種別: " + entry.Kind + " / 状態: " + entry.EffectiveState(at)
                    + "\n表示基準: " + at.ToString("O", CultureInfo.InvariantCulture) + "\n発生日: " + entry.OccurredOn + " / 記録日時: " + entry.RecordedAt
                    + "\n有効期限: " + (entry.ValidUntil.Length == 0 ? "未指定" : entry.ValidUntil) + "\n件名: " + entry.Title + "\n本文:\n" + entry.Content
                    + "\n根拠メモ: " + entry.EvidenceNote + "\n変更理由: " + entry.Reason + "\n根拠資料（内容は含めない）:\n");
                text.Append(MemoryDecisionSourceText(entry));
                foreach (var source in entry.SourceReceiptIds)
                {
                    var receipt = ReadReceipt(source); VerifyObject(receipt);
                    text.Append("- ").Append(receipt.OriginalName).Append(" / 受領ID: ").Append(receipt.Id).Append(" / SHA-256: ").Append(receipt.Hash).Append('\n');
                }
                if (entry.SourceReceiptIds.Count == 0) text.Append("根拠ファイルなし。口頭確認等の根拠メモを参照。\n");
                if (entry.ConflictingItemId.Length > 0) text.Append("矛盾候補: ").Append(entry.ConflictingItemId).Append(" / 参照版: ").Append(entry.ConflictingRevision.ToString(CultureInfo.InvariantCulture)).Append("（参照先の本文は含めない）\n");
                if (text.Length > ManualAiExchange.MaxTextLength) throw new InvalidDataException("相談用の参考情報が長すぎます。選択内容を確認してください。");
                return text.ToString();
            }
        }
        public void RefreshProjectMemory(Guid projectId, DateTimeOffset at)
        {
            using (_files.Lock())
            { var id = projectId.ToString("N"); RebuildProjectMemoryViews(ReadProject("案件索引/" + id + ".json"), ReadProjectMemory(id), at); }
        }
        private List<ProjectMemoryEntry> ReadProjectMemory(string projectId)
        {
            RequireGuid(projectId); var result = new List<ProjectMemoryEntry>();
            var directory = _files.PathOf("記憶記録/" + projectId); if (!Directory.Exists(directory)) return result;
            var paths = Directory.GetFileSystemEntries(directory).OrderBy(p => p, StringComparer.Ordinal).ToList();
            if (paths.Count > 1000) throw new InvalidDataException("案件記憶の履歴が上限を超えています。");
            var revisions = new Dictionary<string, long>(); var events = new HashSet<string>();
            var decisionSources = new Dictionary<string, DecisionMemorySource>();
            foreach (var path in paths)
            {
                if (!File.Exists(path) || Path.GetExtension(path) != ".json") throw new InvalidDataException("案件記憶に未知のファイル/フォルダがあります。");
                var entry = _files.Read<ProjectMemoryEntry>("記憶記録/" + projectId + "/" + Path.GetFileName(path)); ValidateMemory(entry);
                if (decisionSources.TryGetValue(entry.Id, out var pinnedSource))
                {
                    if (entry.DecisionSource != null && !SameDecisionSource(pinnedSource, entry.DecisionSource))
                        throw new InvalidDataException("記憶の相談判断参照が途中で付け替えられています。");
                    // 旧版の書込みが任意フィールドを落としても、最初の履歴の出典を引き継ぐ。
                    entry.DecisionSource = CopyDecisionSource(pinnedSource);
                }
                else if (entry.DecisionSource != null)
                {
                    if (entry.Revision != 1) throw new InvalidDataException("記憶の途中の版へ相談判断参照を追加できません。");
                    decisionSources.Add(entry.Id, CopyDecisionSource(entry.DecisionSource)!);
                }
                if (entry.ProjectId != projectId || entry.Sequence != result.Count + 1 || Path.GetFileName(path) != MemoryFileName(entry) || !events.Add(entry.EventId)
                    || entry.Revision != (revisions.TryGetValue(entry.Id, out var previous) ? previous : 0) + 1)
                    throw new InvalidDataException("案件記憶のID/履歴/版が不正です。");
                if (entry.ConflictingItemId.Length > 0 && !result.Any(e => e.Id == entry.ConflictingItemId && e.Revision == entry.ConflictingRevision))
                    throw new InvalidDataException("矛盾候補の参照先がありません。");
                foreach (var source in entry.SourceReceiptIds) ReadReceipt(source);
                revisions[entry.Id] = entry.Revision; if (revisions.Count > 200) throw new InvalidDataException("案件記憶の件数が上限を超えています。");
                result.Add(entry);
            }
            return result;
        }
        private static string MemoryFileName(ProjectMemoryEntry entry) => entry.Sequence.ToString("D16", CultureInfo.InvariantCulture) + "_" + entry.EventId + ".json";
        private static void ValidateMemory(ProjectMemoryEntry entry)
        {
            ValidateDecisionSourceShape(entry.DecisionSource);
            RequireGuid(entry.Id); RequireGuid(entry.EventId); RequireGuid(entry.ProjectId);
            if (entry.Version != 1 || entry.Sequence < 1 || entry.Revision < 1 || !entry.UserConfirmed || !MemoryKinds.Contains(entry.Kind) || !MemoryStates.Contains(entry.State)
                || string.IsNullOrWhiteSpace(entry.Title) || entry.Title.Length > 200 || entry.Title.Any(char.IsControl) || string.IsNullOrWhiteSpace(entry.Content) || entry.Content.Length > 8000
                || string.IsNullOrWhiteSpace(entry.Reason) || entry.Reason.Length > 1000 || entry.EvidenceNote == null || entry.EvidenceNote.Length > 2000
                || entry.Content.Any(c => char.IsControl(c) && c != '\n' && c != '\r' && c != '\t')
                || entry.SourceReceiptIds == null || entry.SourceReceiptIds.Count > 20 || entry.SourceReceiptIds.Distinct().Count() != entry.SourceReceiptIds.Count || entry.ConflictingItemId == null)
                throw new InvalidDataException("案件記憶の形式が不正です。件名・本文・変更理由と状態を確認してください。");
            DateTime.ParseExact(entry.OccurredOn, "yyyyMMdd", CultureInfo.InvariantCulture);
            if (entry.ValidUntil == null) throw new InvalidDataException("有効期限が不正です。");
            if (entry.ValidUntil.Length > 0 && DateTime.ParseExact(entry.ValidUntil, "yyyyMMdd", CultureInfo.InvariantCulture) < DateTime.ParseExact(entry.OccurredOn, "yyyyMMdd", CultureInfo.InvariantCulture))
                throw new InvalidDataException("有効期限は発生日以降にしてください。");
            ParseTime(entry.RecordedAt);
            foreach (var source in entry.SourceReceiptIds) RequireGuid(source);
            if (entry.State == "確定" && entry.Kind == "推測") throw new InvalidDataException("推測を確定事項にはできません。種別と根拠を見直してください。");
            if (entry.State == "確定" && (entry.Kind == "事実" || entry.Kind == "正式合意") && entry.SourceReceiptIds.Count == 0 && string.IsNullOrWhiteSpace(entry.EvidenceNote))
                throw new InvalidDataException("確定した事実・合意には根拠資料または口頭確認等の根拠メモが必要です。");
            if (entry.ConflictingItemId.Length > 0)
            { RequireGuid(entry.ConflictingItemId); if (entry.ConflictingItemId == entry.Id || entry.ConflictingRevision < 1) throw new InvalidDataException("矛盾候補の参照が不正です。"); }
            else if (entry.ConflictingRevision != 0) throw new InvalidDataException("矛盾候補の版が不正です。");
        }
        private void RebuildProjectMemoryViews(ProjectStorageManifest project, List<ProjectMemoryEntry> entries, DateTimeOffset at)
        {
            if (entries.Count == 0) return;
            var current = entries.GroupBy(e => e.Id).Select(g => g.Last()).OrderBy(e => e.Kind).ThenBy(e => e.OccurredOn, StringComparer.Ordinal).ThenBy(e => e.Id).ToList();
            var header = "# 案件記憶\n\n案件: " + Text(project.InitialName) + " / " + project.ProjectId + "\n\n表示基準日: " + at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                + "。期限切れは表示上の判定で、履歴の状態を自動変更しない。\n\n本人が入力・確認した記録。種別・根拠を参照し、相手希望や推測を正式合意と混同しない。\n\n";
            var summary = new StringBuilder(header); var history = new StringBuilder(header.Replace("# 案件記憶", "# 案件記憶履歴"));
            foreach (var entry in current) Append(summary, entry, false);
            foreach (var entry in entries) Append(history, entry, true);
            _files.WriteView(project.RelativeDirectory + "/案件記憶.md", summary.ToString());
            _files.WriteView(project.RelativeDirectory + "/案件記憶履歴.md", history.ToString());
            void Append(StringBuilder text, ProjectMemoryEntry entry, bool old)
            {
                ValidateMemoryDecisionReference(entry, false);
                text.Append(old ? "### " + entry.Id + "-r" + entry.Revision : "## " + Text(entry.Title)).Append("\n\n");
                if (old) text.Append("件名: ").Append(Text(entry.Title)).Append("\n\n");
                text.Append("種別: ").Append(entry.Kind).Append(" / 状態: ").Append(entry.EffectiveState(at)).Append(" / 版: ").Append(entry.Revision)
                    .Append("\n\n発生日: ").Append(entry.OccurredOn).Append(" / 記録日時: ").Append(entry.RecordedAt).Append(" / 有効期限: ").Append(entry.ValidUntil.Length == 0 ? "未指定" : entry.ValidUntil).Append("\n\n");
                foreach (var line in entry.Content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')) text.Append("> ").Append(Text(line)).Append('\n');
                text.Append("\n変更理由: ").Append(Text(entry.Reason)).Append("\n\n根拠メモ: ").Append(Text(entry.EvidenceNote)).Append("\n\n");
                text.Append(MemoryDecisionSourceText(entry));
                foreach (var source in entry.SourceReceiptIds)
                { var receipt = ReadReceipt(source); text.Append("- ").Append(Text(receipt.OriginalName)).Append(" ").Append(Link(project.RelativeDirectory, receipt)).Append("\n"); }
                if (entry.SourceReceiptIds.Count == 0) text.Append("- 根拠ファイルなし。口頭確認等の内容は根拠メモを参照。\n");
                if (entry.ConflictingItemId.Length > 0) text.Append("\n矛盾候補（自動判定ではない）: [参照時の版](").Append(Uri.EscapeDataString("案件記憶履歴.md")).Append('#').Append(entry.ConflictingItemId).Append("-r").Append(entry.ConflictingRevision).Append(")\n");
                text.Append("\n記憶ID: ").Append(entry.Id).Append(" / [変更履歴](").Append(Uri.EscapeDataString("案件記憶履歴.md")).Append('#').Append(entry.Id).Append("-r").Append(entry.Revision).Append(")\n\n");
            }
        }
        private void ValidateMemoryBackup()
        {
            var root = _files.PathOf("記憶記録"); if (!Directory.Exists(root)) return;
            foreach (var path in Directory.GetFileSystemEntries(root))
            {
                var id = Path.GetFileName(path); RequireGuid(id); _files.PathOf("記憶記録/" + id);
                if (!Directory.Exists(path)) throw new InvalidDataException("案件記憶に未知のファイルがあります。");
                ReadProject("案件索引/" + id + ".json");
                foreach (var entry in ReadProjectMemory(id)) ValidateMemoryDecisionReference(entry, false);
            }
        }
    }
}
