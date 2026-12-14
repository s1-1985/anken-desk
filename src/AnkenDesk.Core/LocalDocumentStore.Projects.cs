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
        public string EnsureProjectDirectory(SalesProject project)
        { using (_files.Lock()) return _files.PathOf(EnsureProject(project).RelativeDirectory); }

        public IReadOnlyList<DocumentAssignment> ListAssignments()
        {
            using (_files.Lock()) return CurrentAssignments(ReadAssignments()).Where(a => a.Active).ToList();
        }

        /// <summary>各資料と案件の今の関連。本人が外した関連（Active=false）も含める。取り込み直しで外した関連を戻さないために使う。</summary>
        public IReadOnlyList<DocumentAssignment> ListAssignmentsIncludingRemoved()
        {
            using (_files.Lock()) return CurrentAssignments(ReadAssignments()).ToList();
        }

        /// <summary>新しい関連/分類、または訂正を追記する。同じ関連の再実行ではイベントを増やさない。</summary>
        public void Assign(string receiptId, SalesProject project, string category, string reason, DateTimeOffset now)
        { ChangeAssignment(receiptId, project, category, reason, now, true); }

        public void Unassign(string receiptId, SalesProject project, string reason, DateTimeOffset now)
        { ChangeAssignment(receiptId, project, "その他", reason, now, false); }

        /// <summary>追跡による初回関連のみ。本人の分類訂正・関連解除を再取得で上書きしない。</summary>
        public void AssignInitially(string receiptId, SalesProject project, string category, string reason, DateTimeOffset now)
        { ChangeAssignment(receiptId, project, category, reason, now, true, true); }

        private void ChangeAssignment(string receiptId, SalesProject project, string category, string reason, DateTimeOffset now, bool active, bool onlyInitial = false, Func<DocumentReceipt, List<DocumentAssignment>, string>? classify = null)
        {
            if (!Categories.Contains(category)) throw new ArgumentException("分類を選んでください。");
            if (reason == null || reason.Length > 2000) throw new ArgumentException("変更理由は2000文字以内で入力してください。");
            using (_files.Lock())
            {
                var receipt = ReadReceipt(receiptId);
                VerifyObject(receipt);
                var events = ReadAssignments();
                if (classify != null)
                {
                    reason = classify(receipt, events);
                    if (reason == null || reason.Length > 2000) throw new InvalidDataException("分類の根拠が長すぎます。");
                }
                var manifest = EnsureProject(project);
                var previous = CurrentAssignments(events).SingleOrDefault(a => a.ProjectId == manifest.ProjectId && a.ReceiptId == receipt.Id);
                if ((onlyInitial && previous != null) || (previous == null && !active) || (previous != null && previous.Active == active && (!active || previous.Category == category)))
                { RebuildViews(manifest); return; }
                var sequence = events.Count == 0 ? 1 : checked(events.Max(a => a.Sequence) + 1);
                var assignment = new DocumentAssignment
                {
                    Id = Guid.NewGuid().ToString("N"), Sequence = sequence, ProjectId = manifest.ProjectId, ReceiptId = receipt.Id,
                    Hash = receipt.Hash, Category = active ? category : previous!.Category, Active = active,
                    RecordedAt = now.ToString("O", CultureInfo.InvariantCulture), Reason = reason,
                };
                _files.WriteNew("関連付け記録/" + sequence.ToString("D16", CultureInfo.InvariantCulture) + "_" + assignment.Id + ".json", assignment);
                // イベントの確定を先行。MD更新失敗でも次の回復で再生成できる。
                try { RebuildViews(manifest); }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
                { throw new InvalidDataException("関連の記録は保存済みですが、表示ファイルの更新を保留しました。" + ex.Message, ex); }
            }
        }

        private ProjectStorageManifest EnsureProject(SalesProject project)
        {
            if (project == null || project.Id == Guid.Empty || string.IsNullOrWhiteSpace(project.Name))
                throw new ArgumentException("保存済みの営業案件を選んでください。");
            var id = project.Id.ToString("N");
            var index = "案件索引/" + id + ".json";
            if (File.Exists(_files.PathOf(index))) return ReadProject(index);
            // フォルダ生成後、索引の公開前に中断していても同じIDのフォルダを再利用する。
            var recovered = new List<ProjectStorageManifest>();
            foreach (var path in Directory.GetDirectories(_files.PathOf("営業案件")))
            {
                var relative = "営業案件/" + Path.GetFileName(path) + "/project.json";
                if (!File.Exists(_files.PathOf(relative))) continue;
                var candidate = ReadProject(relative);
                if (candidate.ProjectId == id) recovered.Add(candidate);
            }
            if (recovered.Count > 1) throw new InvalidDataException("同じ案件IDのフォルダが複数あります。保存先を確認してください。");
            if (recovered.Count == 1)
            {
                _files.WriteNew(index, recovered[0]);
                return recovered[0];
            }
            var displayName = Sanitizer.FileName(project.Name);
            if (displayName.Length > WorkspacePathLimit.MaxProjectNameLength)
            { displayName = displayName.Substring(0, char.IsHighSurrogate(displayName[WorkspacePathLimit.MaxProjectNameLength - 1]) ? WorkspacePathLimit.MaxProjectNameLength - 1 : WorkspacePathLimit.MaxProjectNameLength); }
            var relativeDirectory = "営業案件/" + project.CreatedAt.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "　" + displayName + "　" + id;
            var directory = _files.PathOf(relativeDirectory);
            // 派生MDと原子的保存の一時名の分も予約する。
            if (directory.Length > WorkspacePathLimit.MaxProjectDirectoryLength) throw new InvalidDataException("資料保管ルートが長すぎます。短い保存先を指定してください。");
            if (Directory.Exists(directory)) throw new InvalidDataException("所有者を確認できない既存フォルダがあります。");
            _files.MakeDirectory(relativeDirectory);
            var manifest = new ProjectStorageManifest { ProjectId = id, InitialName = project.Name, RelativeDirectory = relativeDirectory };
            _files.WriteNew(relativeDirectory + "/project.json", manifest);
            _files.WriteNew(index, manifest);
            RebuildViews(manifest);
            return manifest;
        }

        private ProjectStorageManifest ReadProject(string relative)
        {
            var manifest = _files.Read<ProjectStorageManifest>(relative);
            RequireGuid(manifest.ProjectId);
            if (manifest.Version != 1 || manifest.InitialName == null || manifest.RelativeDirectory == null || !manifest.RelativeDirectory.StartsWith("営業案件/", StringComparison.Ordinal)
                || manifest.RelativeDirectory.Substring("営業案件/".Length).Contains('/'))
                throw new InvalidDataException("案件の保存索引が不正です。");
            if (relative.StartsWith("案件索引/", StringComparison.Ordinal) && Path.GetFileNameWithoutExtension(relative) != manifest.ProjectId)
                throw new InvalidDataException("案件索引のIDが一致しません。");
            _files.PathOf(manifest.RelativeDirectory);
            var ownerPath = manifest.RelativeDirectory + "/project.json";
            if (relative != ownerPath)
            {
                var owner = _files.Read<ProjectStorageManifest>(ownerPath);
                if (owner.ProjectId != manifest.ProjectId || owner.RelativeDirectory != manifest.RelativeDirectory)
                    throw new InvalidDataException("案件フォルダの所有IDが一致しません。");
            }
            return manifest;
        }

        private List<DocumentAssignment> ReadAssignments()
        {
            var result = new List<DocumentAssignment>();
            foreach (var path in Directory.GetFiles(_files.PathOf("関連付け記録"), "*.json").OrderBy(p => p, StringComparer.Ordinal))
            {
                var assignment = _files.Read<DocumentAssignment>("関連付け記録/" + Path.GetFileName(path));
                RequireGuid(assignment.Id); RequireGuid(assignment.ProjectId); RequireGuid(assignment.ReceiptId);
                if (assignment.Version != 1 || assignment.Sequence <= 0 || assignment.Reason == null || !Categories.Contains(assignment.Category)
                    || Path.GetFileName(path) != assignment.Sequence.ToString("D16", CultureInfo.InvariantCulture) + "_" + assignment.Id + ".json")
                    throw new InvalidDataException("関連付けイベントの形式が不正です。");
                var receipt = ReadReceipt(assignment.ReceiptId);
                if (receipt.Hash != assignment.Hash) throw new InvalidDataException("関連付けの原本IDが一致しません。");
                ParseTime(assignment.RecordedAt);
                result.Add(assignment);
            }
            if (result.Select(a => a.Sequence).Distinct().Count() != result.Count)
                throw new InvalidDataException("関連付けイベントの順序が重複しています。");
            return result;
        }

        private static IEnumerable<DocumentAssignment> CurrentAssignments(IEnumerable<DocumentAssignment> events) => events
            .GroupBy(a => a.ProjectId + ":" + a.ReceiptId).Select(g => g.OrderByDescending(a => a.Sequence).First());

        private void RebuildViews(ProjectStorageManifest project)
        {
            var events = ReadAssignments().Where(a => a.ProjectId == project.ProjectId).ToList();
            var current = CurrentAssignments(events).Where(a => a.Active)
                .GroupBy(a => a.Hash + ":" + a.Category).Select(g => g.OrderByDescending(a => a.Sequence).First()).ToList();
            var header = "# " + Text(project.InitialName) + "\n\n案件ID: " + project.ProjectId
                + "\n\nこのファイルは原始記録から生成した表示用一覧。直接編集すると上書きを停止する。\n\n";
            var index = new StringBuilder(header + "| 分類 | 原本 | 元のファイル名 | 日付と根拠 |\n|---|---|---|---|\n");
            foreach (var assignment in current.OrderBy(a => a.Category).ThenBy(a => a.Sequence))
            {
                var receipt = ReadReceipt(assignment.ReceiptId);
                index.Append("| ").Append(Text(assignment.Category)).Append(" | ")
                    .Append(Link(project.RelativeDirectory, receipt)).Append(" | ").Append(Text(receipt.OriginalName)).Append(" | ")
                    .Append(Text(receipt.DateDisplay)).Append(" |\n");
            }
            _files.WriteView(project.RelativeDirectory + "/資料一覧.md", index.ToString());
            foreach (var category in events.Select(a => a.Category).Distinct())
            {
                var directory = project.RelativeDirectory + "/" + category;
                _files.MakeDirectory(directory);
                var lines = current.Where(a => a.Category == category).OrderBy(a => a.Sequence)
                    .Select(a => "- " + Link(directory, ReadReceipt(a.ReceiptId))).ToList();
                _files.WriteView(directory + "/資料一覧.md", header + "分類: " + category + "\n\n"
                    + (lines.Count == 0 ? "現在の関連資料はない。\n" : string.Join("\n", lines) + "\n"));
            }
            var log = new StringBuilder(header + "## 経過（発生日時順）\n\n");
            foreach (var assignment in events.OrderBy(a => ParseTime(a.RecordedAt)).ThenBy(a => a.Sequence))
            {
                var receipt = ReadReceipt(assignment.ReceiptId);
                log.Append("- ").Append(assignment.RecordedAt).Append(assignment.Active ? "　関連付け/分類：" : "　関連解除：")
                    .Append(Text(assignment.Category)).Append("　").Append(Link(project.RelativeDirectory, receipt))
                    .Append("\n  - 記録ID: ").Append(assignment.Id).Append(" / 受領ID: ").Append(receipt.Id)
                    .Append(" / 受領日時: ").Append(receipt.ReceivedAt).Append("\n  - 理由: ").Append(Text(assignment.Reason)).Append('\n');
            }
            _files.WriteView(project.RelativeDirectory + "/案件経過ログ.md", log.ToString());
        }

        private string Link(string from, DocumentReceipt receipt)
        {
            var depth = from.Split('/').Length;
            var relative = string.Concat(Enumerable.Repeat("../", depth)) + ObjectPath(receipt);
            var target = string.Join("/", relative.Split('/').Select(p => p == ".." ? p : Uri.EscapeDataString(p)));
            return "[原本](" + target + ")";
        }

        private static string Text(string value) => value.Replace("\\", "\\\\").Replace("|", "\\|")
            .Replace("[", "\\[").Replace("]", "\\]").Replace("<", "&lt;").Replace(">", "&gt;")
            .Replace("*", "\\*").Replace("_", "\\_").Replace("`", "\\`").Replace("#", "\\#")
            .Replace("\r", " ").Replace("\n", " ");
    }
}
