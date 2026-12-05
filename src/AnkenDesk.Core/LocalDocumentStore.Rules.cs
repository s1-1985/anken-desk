using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace AnkenDesk.Core
{
    public sealed partial class LocalDocumentStore
    {
        public IReadOnlyList<ClassificationRule> ListClassificationRules(bool includeHistory = false)
        {
            using (_files.Lock())
            {
                var all = ReadClassificationRules();
                return includeHistory ? all : all.GroupBy(r => r.Id).Select(g => g.OrderByDescending(r => r.Revision).First()).OrderBy(r => r.Name, StringComparer.Ordinal).ToList();
            }
        }
        public ClassificationRule SaveClassificationRule(ClassificationRule input, long expectedRevision, DateTimeOffset now)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            // 呼出側の可変オブジェクトを保存データとして再利用しない。
            var rule = new ClassificationRule { Id = input.Id, Name = input.Name?.Trim() ?? "", ProjectId = input.ProjectId,
                Category = input.Category, Words = NormalizeWords(input.Words), Extension = NormalizeExtension(input.Extension), Enabled = input.Enabled,
                Automatic = input.Automatic, SourceReceiptId = input.SourceReceiptId, Reason = input.Reason?.Trim() ?? "" };
            using (_files.Lock())
            {
                var history = ReadClassificationRules();
                if (string.IsNullOrEmpty(rule.Id))
                { if (expectedRevision != 0) throw new InvalidOperationException("新規規則の版が不正です。"); rule.Id = Guid.NewGuid().ToString("N"); }
                RequireGuid(rule.Id);
                var previous = history.LastOrDefault(r => r.Id == rule.Id);
                if ((previous?.Revision ?? 0) != expectedRevision || (previous == null && expectedRevision != 0))
                    throw new InvalidOperationException("分類規則が変更されています。読み直してから保存してください。");
                rule.EventId = Guid.NewGuid().ToString("N"); rule.Sequence = history.Count + 1; rule.Revision = checked(expectedRevision + 1);
                rule.RecordedAt = now.ToString("O", CultureInfo.InvariantCulture);
                ValidateRule(rule);
                if (history.Count >= 10000 || (previous == null && history.Select(r => r.Id).Distinct().Count() >= 1000)) throw new InvalidDataException("分類規則の保存上限です。");
                if (rule.SourceReceiptId.Length > 0) VerifyObject(ReadReceipt(rule.SourceReceiptId));
                _files.MakeDirectory("分類規則");
                _files.WriteNew("分類規則/" + RuleFileName(rule), rule); return rule;
            }
        }
        public ClassificationSuggestion SuggestClassification(string receiptId, IReadOnlyList<SalesProject> projects)
        {
            using (_files.Lock())
            {
                var receipt = ReadReceipt(receiptId); VerifyObject(receipt);
                return SuggestClassificationLocked(receipt, projects, ReadAssignments());
            }
        }
        /// <summary>本人が確認した候補。確認後に規則/案件/関連履歴が変われば適用しない。</summary>
        public void ApplyClassificationSuggestion(string receiptId, Guid projectId, string category, string reviewToken,
            IReadOnlyList<SalesProject> projects, DateTimeOffset now)
        { ApplyClassification(receiptId, projectId, category, reviewToken, projects, now, false); }

        /// <summary>自動指定された規則だけが単一の分類先に一致した場合に初回関連する。</summary>
        public bool ApplyAutomaticClassification(string receiptId, IReadOnlyList<SalesProject> projects, DateTimeOffset now)
        {
            var suggestion = SuggestClassification(receiptId, projects);
            if (!suggestion.CanAutomaticallyApply) return false;
            var candidate = suggestion.Candidates[0];
            ApplyClassification(receiptId, candidate.ProjectId, candidate.Category, suggestion.ReviewToken, projects, now, true); return true;
        }
        private void ApplyClassification(string receiptId, Guid projectId, string category, string reviewToken,
            IReadOnlyList<SalesProject> projects, DateTimeOffset now, bool automatic)
        {
            var project = projects.SingleOrDefault(p => p.Id == projectId && !p.IsClosed) ?? throw new InvalidOperationException("分類先の営業案件がないか、完了しています。");
            // 規則と関連履歴の再確認から追記までを、既存の保管庫ロックの中で行う。
            string reason = "";
            ChangeAssignment(receiptId, project, category, reason, now, true, false, (receipt, events) =>
            {
                var current = SuggestClassificationLocked(receipt, projects, events);
                if (current.HasAssignmentHistory || current.TooManyMatches || current.ReviewToken != reviewToken
                    || (automatic && !current.CanAutomaticallyApply)) throw new InvalidOperationException("分類候補または関連履歴が変わりました。候補を読み直してください。");
                var candidate = current.Candidates.SingleOrDefault(c => c.ProjectId == projectId && c.Category == category && c.Available)
                    ?? throw new InvalidOperationException("指定された分類候補がありません。");
                return "分類規則（" + (automatic ? "自動" : "本人確認") + "）: " + string.Join(",", candidate.Rules.Select(r => r.Id + "@" + r.Revision.ToString(CultureInfo.InvariantCulture)));
            });
        }
        private ClassificationSuggestion SuggestClassificationLocked(DocumentReceipt receipt, IReadOnlyList<SalesProject> projects, List<DocumentAssignment> events)
        {
            var rules = ReadClassificationRules().GroupBy(r => r.Id).Select(g => g.Last()).Where(r => r.Enabled
                && Words(r.Words).All(w => receipt.OriginalName.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)
                && (r.Extension.Length == 0 || string.Equals(Path.GetExtension(receipt.OriginalName), r.Extension, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
            var result = new ClassificationSuggestion { ReceiptId = receipt.Id, HasAssignmentHistory = events.Any(a => a.ReceiptId == receipt.Id), TooManyMatches = rules.Count > 20 };
            var evidence = new List<string> { receipt.Id, receipt.Hash, receipt.OriginalName };
            foreach (var group in rules.GroupBy(r => r.ProjectId + ":" + r.Category))
            {
                var first = group.First(); var project = projects.SingleOrDefault(p => p.Id.ToString("N") == first.ProjectId);
                var candidate = new ClassificationCandidate { ProjectId = Guid.ParseExact(first.ProjectId, "N"), ProjectName = project?.Name ?? "案件情報なし",
                    Category = first.Category, Available = project != null && !project.IsClosed };
                candidate.Rules.AddRange(group); result.Candidates.Add(candidate);
                evidence.Add(first.ProjectId); evidence.Add(first.Category); evidence.Add(project?.Revision.ToString(CultureInfo.InvariantCulture) ?? "missing"); evidence.Add(candidate.Available.ToString());
                evidence.AddRange(group.Select(r => TrackedMailIdentity.Digest(r.Id, r.Revision.ToString(CultureInfo.InvariantCulture), r.Name, r.Words, r.Extension, r.Enabled.ToString(), r.Automatic.ToString(), r.SourceReceiptId, r.Reason, r.RecordedAt)));
            }
            result.ReviewToken = TrackedMailIdentity.Digest(evidence.ToArray()); return result;
        }
        private List<ClassificationRule> ReadClassificationRules()
        {
            var result = new List<ClassificationRule>();
            var directory = _files.PathOf("分類規則"); if (!Directory.Exists(directory)) return result;
            var paths = Directory.GetFileSystemEntries(directory).OrderBy(p => p, StringComparer.Ordinal).ToList();
            if (paths.Count > 10000) throw new InvalidDataException("分類規則の履歴件数が上限を超えています。");
            var revisions = new Dictionary<string, long>(); var eventIds = new HashSet<string>();
            foreach (var path in paths)
            {
                if (!File.Exists(path) || Path.GetExtension(path) != ".json") throw new InvalidDataException("分類規則に未知のファイル/フォルダがあります。");
                var rule = _files.Read<ClassificationRule>("分類規則/" + Path.GetFileName(path)); ValidateRule(rule);
                if (rule.Sequence != result.Count + 1 || Path.GetFileName(path) != RuleFileName(rule) || !eventIds.Add(rule.EventId)
                    || rule.Revision != (revisions.TryGetValue(rule.Id, out var previous) ? previous : 0) + 1)
                    throw new InvalidDataException("分類規則の履歴/版が不正です。");
                if (rule.SourceReceiptId.Length > 0) ReadReceipt(rule.SourceReceiptId);
                revisions[rule.Id] = rule.Revision; if (revisions.Count > 1000) throw new InvalidDataException("分類規則が上限を超えています。"); result.Add(rule);
            }
            return result;
        }
        private static string RuleFileName(ClassificationRule rule) => rule.Sequence.ToString("D16", CultureInfo.InvariantCulture) + "_" + rule.EventId + ".json";
        private static string[] Words(string words) => words.Split(new[] { ' ', '　', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        private static string NormalizeWords(string words)
        {
            if (words == null || words.Length > 1000) throw new ArgumentException("ファイル名の検索語を入力してください。");
            var terms = Words(words).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (terms.Length == 0 || terms.Length > 10 || terms.Any(w => w.Length > 100) || string.Concat(terms).Length < 2)
                throw new ArgumentException("検索語は合計2文字以上・10語以内、1語100文字以内で入力してください。");
            return string.Join(" ", terms);
        }
        private static string NormalizeExtension(string extension)
        {
            if (extension == null) throw new ArgumentException("拡張子は空欄または英数字で指定してください。");
            extension = extension.Trim().ToLowerInvariant(); if (extension.Length == 0) return "";
            if (!extension.StartsWith(".", StringComparison.Ordinal)) extension = "." + extension;
            if (extension.Length < 2 || extension.Length > 11 || extension.Skip(1).Any(c => !((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))))
                throw new ArgumentException("拡張子は英数字10文字以内で指定してください。");
            return extension;
        }
        private static void ValidateRule(ClassificationRule rule)
        {
            RequireGuid(rule.Id); RequireGuid(rule.EventId); RequireGuid(rule.ProjectId);
            if (rule.Version != 1 || rule.Sequence < 1 || rule.Revision < 1 || string.IsNullOrWhiteSpace(rule.Name) || rule.Name.Length > 100
                || rule.Name.Any(char.IsControl) || rule.Reason == null || rule.Reason.Length == 0 || rule.Reason.Length > 1000 || rule.SourceReceiptId == null
                || !Categories.Contains(rule.Category) || NormalizeWords(rule.Words) != rule.Words || NormalizeExtension(rule.Extension) != rule.Extension)
                throw new InvalidDataException("分類規則の形式が不正です。");
            if (rule.SourceReceiptId.Length > 0) RequireGuid(rule.SourceReceiptId);
            ParseTime(rule.RecordedAt);
        }
    }
}
