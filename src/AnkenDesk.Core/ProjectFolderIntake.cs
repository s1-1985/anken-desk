using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;

namespace AnkenDesk.Core
{
    /// <summary>案件フォルダの中の1ファイルの扱い。</summary>
    public sealed class FolderIntakeItem
    {
        public const string New = "新規";
        public const string Changed = "内容が変わった";
        public const string Done = "取込済み";
        public const string SameContent = "同じ内容をこの案件で取込済み";
        /// <summary>保管庫には取り込んであるが、この案件とは関連付けていない（ほかの画面から取り込んだものなど）。原本を増やさず関連付けだけ行う。</summary>
        public const string NotLinked = "取込済み・この案件へ関連付け";
        /// <summary>本人がこの案件との関連を外した。取り込み直さない。</summary>
        public const string Removed = "この案件から外した";

        public string FullPath { get; internal set; } = "";
        public string RelativePath { get; internal set; } = "";
        public string Category { get; internal set; } = "その他";
        public string Status { get; internal set; } = New;
        /// <summary>NotLinkedのとき、関連付ける既存の受領記録。</summary>
        public string ExistingReceiptId { get; internal set; } = "";
        public bool WillImport => Status == New || Status == Changed || Status == NotLinked;
    }

    /// <summary>取り込む前に確認画面で見せる内容。この時点では何も書き込まない。</summary>
    public sealed class FolderIntakePlan
    {
        public Guid ProjectId { get; internal set; }
        public string FolderPath { get; internal set; } = "";
        public IReadOnlyList<FolderIntakeItem> Items { get; internal set; } = Array.Empty<FolderIntakeItem>();
        /// <summary>読まなかったもの（一時ファイル・隠しファイル・リンク・中の案件のフォルダなど）と理由。</summary>
        public IReadOnlyList<string> Excluded { get; internal set; } = Array.Empty<string>();
        /// <summary>ファイルが多すぎて、途中で数えるのをやめた。</summary>
        public bool Truncated { get; internal set; }
        public int ImportCount => Items.Count(i => i.WillImport);
    }

    public sealed class FolderIntakeResult
    {
        public int Imported { get; internal set; }
        public IReadOnlyList<string> Errors { get; internal set; } = Array.Empty<string>();
    }

    /// <summary>
    /// 営業案件のフォルダ（Work space＼_営業案件＼…）に本人が置いたファイルを、資料の保管庫へ取り込み、その案件の資料にする。
    /// 元のファイルは読むだけで、移動・変更・削除しない。同じ場所・同じ内容の取込済みファイルは取り込み直さない。
    /// </summary>
    public static class ProjectFolderIntake
    {
        public const int MaxFiles = 1000;
        public const string ReasonPrefix = "案件フォルダから取り込み: ";

        private static readonly string[] IgnoredNames = { "thumbs.db", "desktop.ini", ".ds_store" };
        private static readonly string[] IgnoredExtensions = { ".tmp", ".lnk", ".url" };
        private static readonly Regex NumberPrefix = new Regex(@"^\d+[\.．、_\s　]*", RegexOptions.CultureInvariant);

        /// <summary>
        /// 取り込む候補を数える。
        /// </summary>
        /// <param name="otherProjectFolders">ほかの案件のフォルダ（中の案件のフォルダは親のフォルダの中にあるため、親の取り込みでは読まない）。</param>
        public static FolderIntakePlan Plan(LocalDocumentStore store, SalesProject project, string workspaceRoot, IEnumerable<string> otherProjectFolders)
        {
            if (store == null) throw new ArgumentNullException(nameof(store));
            if (project == null) throw new ArgumentNullException(nameof(project));
            if (project.FolderPath.Length == 0)
                throw new InvalidOperationException("この案件のフォルダがまだありません。「概要・品番」の「フォルダを作る…」で作ってください。");
            var folder = ProjectFolders.FullPath(workspaceRoot, project.FolderPath);
            if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("案件のフォルダが見つかりません。\r\n" + folder);
            try { ProjectFolders.CheckNoLinks(workspaceRoot, folder); }
            catch (InvalidOperationException ex) { throw new InvalidOperationException("案件のフォルダがWork spaceの外を指しているため、取り込めません。\r\n" + ex.Message, ex); }
            var storeRoot = Normalize(store.Root);
            if (IsSameOrInside(Normalize(folder), storeRoot) || IsSameOrInside(storeRoot, Normalize(folder)))
                throw new InvalidOperationException("案件のフォルダと資料の保管庫が重なっているため、取り込めません。");

            var skipDirs = new HashSet<string>((otherProjectFolders ?? Enumerable.Empty<string>()).Select(Normalize), StringComparer.OrdinalIgnoreCase);
            skipDirs.Remove(Normalize(folder));
            skipDirs.Add(storeRoot);

            var receipts = store.ListReceipts();
            var projectId = project.Id.ToString("N");
            var assignments = store.ListAssignmentsIncludingRemoved().Where(a => a.ProjectId == projectId).ToList();
            var linked = assignments.ToDictionary(a => a.ReceiptId, a => a.Active, StringComparer.Ordinal);
            var assignedHashes = new HashSet<string>(assignments.Where(a => a.Active).Select(a => a.Hash), StringComparer.OrdinalIgnoreCase);
            var bySource = receipts.ToLookup(r => Normalize(r.SourcePath), StringComparer.OrdinalIgnoreCase);

            var items = new List<FolderIntakeItem>();
            var excluded = new List<string>();
            var truncated = false;
            var pending = new Stack<string>();
            pending.Push(folder);
            while (pending.Count > 0 && !truncated)
            {
                var dir = pending.Pop();
                string[] files, dirs;
                try
                {
                    files = Directory.GetFiles(dir);
                    dirs = Directory.GetDirectories(dir);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    excluded.Add(Relative(folder, dir) + "（読めない: " + ex.Message + "）");
                    continue;
                }
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (var file in files)
                {
                    var why = IgnoreReason(file);
                    if (why != null) { excluded.Add(Relative(folder, file) + "（" + why + "）"); continue; }
                    if (items.Count >= MaxFiles) { truncated = true; break; }
                    string hash;
                    try { hash = DocumentStoreFiles.HashFile(file); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    { excluded.Add(Relative(folder, file) + "（読めない: " + ex.Message + "）"); continue; }
                    var full = Normalize(file);
                    var fromHere = bySource[full].ToList();
                    var sameFile = fromHere.Where(r => string.Equals(r.Hash, hash, StringComparison.OrdinalIgnoreCase)).ToList();
                    var existing = "";
                    string status;
                    if (sameFile.Any(r => linked.TryGetValue(r.Id, out var active) && active)) status = FolderIntakeItem.Done;
                    else if (sameFile.Any(r => linked.ContainsKey(r.Id))) status = FolderIntakeItem.Removed; // 本人が外した関連は戻さない
                    else if (assignedHashes.Contains(hash)) status = FolderIntakeItem.SameContent;
                    else if (sameFile.Count > 0) { status = FolderIntakeItem.NotLinked; existing = sameFile.OrderByDescending(r => r.ReceivedAt, StringComparer.Ordinal).First().Id; }
                    else status = fromHere.Count > 0 ? FolderIntakeItem.Changed : FolderIntakeItem.New;
                    var relative = Relative(folder, file);
                    items.Add(new FolderIntakeItem { FullPath = full, RelativePath = relative, Category = CategoryFor(relative), Status = status, ExistingReceiptId = existing });
                }
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                for (var i = dirs.Length - 1; i >= 0; i--)
                {
                    var sub = dirs[i];
                    var name = Path.GetFileName(sub);
                    FileAttributes attributes;
                    try { attributes = File.GetAttributes(sub); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { excluded.Add(Relative(folder, sub) + "（読めない）"); continue; }
                    if ((attributes & FileAttributes.ReparsePoint) != 0) excluded.Add(Relative(folder, sub) + "（リンク）");
                    else if ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 || name.StartsWith(".", StringComparison.Ordinal))
                        excluded.Add(Relative(folder, sub) + "（隠しフォルダ）");
                    else if (skipDirs.Contains(Normalize(sub))) excluded.Add(Relative(folder, sub) + "（別の案件のフォルダ）");
                    else pending.Push(sub);
                }
            }
            return new FolderIntakePlan { ProjectId = project.Id, FolderPath = folder, Items = items, Excluded = excluded, Truncated = truncated };
        }

        /// <summary>計画のうち「新規」「内容が変わった」「取込済み・この案件へ関連付け」だけを取り込み、その案件の資料にする。1件の失敗で全体を止めない。</summary>
        public static FolderIntakeResult Import(LocalDocumentStore store, SalesProject project, FolderIntakePlan plan, DateTimeOffset now)
        {
            if (store == null) throw new ArgumentNullException(nameof(store));
            if (project == null) throw new ArgumentNullException(nameof(project));
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (plan.ProjectId != project.Id) throw new InvalidOperationException("確認した案件と、取り込む案件が違います。");
            var errors = new List<string>();
            var imported = 0;
            foreach (var item in plan.Items.Where(i => i.WillImport))
            {
                try
                {
                    var receiptId = item.Status == FolderIntakeItem.NotLinked ? item.ExistingReceiptId : store.Receive(item.FullPath, Guid.NewGuid(), now).Id;
                    try { store.AssignInitially(receiptId, project, item.Category, ReasonPrefix + item.RelativePath, now); }
                    catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException || ex is SerializationException)
                    { errors.Add(item.RelativePath + "（原本は保存済み。この案件への関連付けを確認）: " + ex.Message); }
                    imported++;
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException || ex is SerializationException)
                { errors.Add(item.RelativePath + ": " + ex.Message); }
            }
            return new FolderIntakeResult { Imported = imported, Errors = errors };
        }

        /// <summary>案件フォルダ直下のフォルダ名が分類名（先頭の番号は無視）なら、その分類。それ以外は「その他」。</summary>
        public static string CategoryFor(string relativePath)
        {
            var parts = relativePath.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) return "その他";
            var name = NumberPrefix.Replace(parts[0], "").Trim();
            return LocalDocumentStore.Categories.FirstOrDefault(c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase)) ?? "その他";
        }

        private static string? IgnoreReason(string file)
        {
            var name = Path.GetFileName(file);
            if (name.StartsWith("~$", StringComparison.Ordinal)) return "Officeの一時ファイル";
            if (IgnoredNames.Contains(name.ToLowerInvariant())) return "Windowsの管理用ファイル";
            if (IgnoredExtensions.Contains(Path.GetExtension(name).ToLowerInvariant())) return "一時ファイル・ショートカット";
            FileAttributes attributes;
            try { attributes = File.GetAttributes(file); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return "読めない"; }
            if ((attributes & FileAttributes.ReparsePoint) != 0) return "リンク";
            if ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 || name.StartsWith(".", StringComparison.Ordinal)) return "隠しファイル";
            return null;
        }

        private static string Normalize(string path) => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        private static bool IsSameOrInside(string path, string root)
            => string.Equals(path, root, StringComparison.OrdinalIgnoreCase) || path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        private static string Relative(string folder, string path)
        {
            var root = Normalize(folder);
            var full = Normalize(path);
            return full.Length > root.Length ? full.Substring(root.Length + 1) : Path.GetFileName(full);
        }
    }
}
