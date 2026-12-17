using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace AnkenDesk.Core
{
    // フォルダの点検（DECISIONS 18、FOLDER_AUDIT.md）。
    // Explorerで直接動かした・足した・消したファイルを、前回の点検の控えと比べて知らせる。
    // 品番の見積フォルダの直下（15個のフォルダの外）に置かれたファイルには、行き先の候補を出す。
    // 点検は読むだけ。ファイルを移すのは、本人が選んで確認したときだけ（無断で変えない）。

    /// <summary>点検したときの1ファイルの記録。</summary>
    [DataContract]
    public sealed class FolderAuditFile
    {
        /// <summary>Work spaceからの相対パス。</summary>
        [DataMember(IsRequired = true)] public string Path { get; set; } = "";
        [DataMember(IsRequired = true)] public long Size { get; set; }
        /// <summary>更新日時（UTCのTicks）。</summary>
        [DataMember(IsRequired = true)] public long WriteTicks { get; set; }
        [DataMember(IsRequired = true)] public long AnkenId { get; set; }
    }

    /// <summary>点検の控え（次の点検で比べる基準）。</summary>
    [DataContract]
    public sealed class FolderAuditSnapshot
    {
        [DataMember(IsRequired = true)] public int Version { get; set; } = 1;
        [DataMember(IsRequired = true)] public string WorkspaceRoot { get; set; } = "";
        [DataMember(IsRequired = true)] public string TakenAt { get; set; } = "";
        [DataMember(IsRequired = true)] public List<FolderAuditFile> Files { get; set; } = new List<FolderAuditFile>();
    }

    public enum FolderChangeKind { Added, Removed, Moved, Modified }

    /// <summary>前回の点検からの変化。</summary>
    public sealed class FolderChange
    {
        public FolderChangeKind Kind { get; internal set; }
        public long AnkenId { get; internal set; }
        /// <summary>前の場所（追加では空）。</summary>
        public string OldPath { get; internal set; } = "";
        /// <summary>今の場所（削除では空）。</summary>
        public string NewPath { get; internal set; } = "";
        public long Size { get; internal set; }
        public DateTime LastWriteUtc { get; internal set; }

        /// <summary>色に頼らない記号つきの名前。</summary>
        public string KindLabel
        {
            get
            {
                switch (Kind)
                {
                    case FolderChangeKind.Added: return "＋ 増えた";
                    case FolderChangeKind.Removed: return "－ なくなった";
                    case FolderChangeKind.Moved: return "→ 名前・場所が変わった";
                    default: return "＊ 中身が変わった";
                }
            }
        }
    }

    /// <summary>品番の見積フォルダの直下（15個のフォルダの外）にあるファイル。</summary>
    public sealed class MisplacedFile
    {
        public long AnkenId { get; internal set; }
        public string FullPath { get; internal set; } = "";
        public string RelativePath { get; internal set; } = "";
        public string FileName { get; internal set; } = "";
        public long Size { get; internal set; }
        public DateTime LastWriteUtc { get; internal set; }
        /// <summary>名前から推した行き先（15個のフォルダのどれか）。推せなければ空。</summary>
        public string SuggestedFolder { get; internal set; } = "";
        public string SuggestionReason { get; internal set; } = "";
    }

    public sealed class FolderAuditResult
    {
        public FolderAuditSnapshot Current { get; internal set; } = new FolderAuditSnapshot();
        /// <summary>比べる控えがあったか（初回・保存先を変えたあとは無い）。</summary>
        public bool HadBaseline { get; internal set; }
        public string BaselineTakenAt { get; internal set; } = "";
        public List<FolderChange> Changes { get; } = new List<FolderChange>();
        public List<MisplacedFile> Misplaced { get; } = new List<MisplacedFile>();
        /// <summary>フォルダが見つからなかった案件（「登録済みの案件のフォルダを確認」で直す）。</summary>
        public List<long> MissingFolderAnkenIds { get; } = new List<long>();
        /// <summary>リンク（ジャンクションなど）なので中を見なかった場所。</summary>
        public List<string> SkippedLinks { get; } = new List<string>();
    }

    public static class FolderAudit
    {
        /// <summary>一度に点検するファイル数の上限。超えたら途中で止めずに断る（不完全な控えを作らないため）。</summary>
        public const int MaxFiles = 200000;

        // 行き先の候補。名前の語（または拡張子）で推す。上から順に見て、最初に当たったもの。
        // 資料の分類ルール（保管庫の案件・分類用）は15個のフォルダとは別物なので使わない。
        private static readonly (string[] Words, string[] Extensions, int Folder)[] Hints =
        {
            (new[] { "要求確認" }, new string[0], 3),
            (new[] { "議事録" }, new string[0], 13),
            (new[] { "社内手配", "手配書（社内）", "手配書(社内)" }, new string[0], 11),
            (new[] { "手配書" }, new string[0], 10),
            (new[] { "測定", "検査成績", "成績書" }, new string[0], 12),
            (new[] { "流動" }, new string[0], 14),
            (new[] { "見積依頼" }, new string[0], 4),
            (new[] { "図面" }, new[] { ".dwg", ".dxf", ".igs", ".iges", ".stp", ".step", ".x_t" }, 2),
        };

        /// <summary>
        /// 登録済みの品番フォルダを読み、前回の控え（null可）と比べる。何も書かない。
        /// </summary>
        public static FolderAuditResult Scan(string workspaceRoot, IEnumerable<AnkenRecord> ankens, FolderAuditSnapshot? previous, DateTimeOffset now)
        {
            if (string.IsNullOrWhiteSpace(workspaceRoot) || !Directory.Exists(workspaceRoot))
                throw new DirectoryNotFoundException("設定された保存ルートがありません。");
            if (ankens == null) throw new ArgumentNullException(nameof(ankens));
            var root = Normalize(workspaceRoot);
            var result = new FolderAuditResult();
            var current = new FolderAuditSnapshot { WorkspaceRoot = root, TakenAt = now.ToString("O") };
            var seenFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var anken in ankens.Where(a => !string.IsNullOrWhiteSpace(a.FolderPath)).OrderBy(a => a.Id))
            {
                var full = Normalize(Path.Combine(root, anken.FolderPath));
                if (!IsUnder(root, full)) continue; // Work spaceの外を指す記録は見ない
                if (!seenFolders.Add(full)) continue; // 同じフォルダを指す案件は最初の1件で数える
                if (!Directory.Exists(full)) { result.MissingFolderAnkenIds.Add(anken.Id); continue; }
                // 品番フォルダ自身だけでなく、Work spaceとの間（得意先・種別のフォルダなど）のリンクも見る。リンク先はWork spaceの外かもしれない
                var link = LinkBetween(root, full);
                if (link != null) { result.SkippedLinks.Add(Relative(root, link)); continue; }
                foreach (var file in Walk(full, result.SkippedLinks, root))
                {
                    if (current.Files.Count >= MaxFiles)
                        throw new InvalidOperationException("ファイルが" + MaxFiles + "個を超えたため、点検をやめました。");
                    var info = new FileInfo(file);
                    current.Files.Add(new FolderAuditFile
                    {
                        Path = Relative(root, file), Size = info.Length, WriteTicks = info.LastWriteTimeUtc.Ticks, AnkenId = anken.Id,
                    });
                    if (string.Equals(Path.GetDirectoryName(file), full, StringComparison.OrdinalIgnoreCase))
                    {
                        var hint = Suggest(info.Name);
                        result.Misplaced.Add(new MisplacedFile
                        {
                            AnkenId = anken.Id, FullPath = file, RelativePath = Relative(root, file), FileName = info.Name,
                            Size = info.Length, LastWriteUtc = info.LastWriteTimeUtc,
                            SuggestedFolder = hint.Folder, SuggestionReason = hint.Reason,
                        });
                    }
                }
            }
            result.Current = current;
            if (previous != null && string.Equals(Normalize(previous.WorkspaceRoot), root, StringComparison.OrdinalIgnoreCase))
            {
                result.HadBaseline = true;
                result.BaselineTakenAt = previous.TakenAt;
                result.Changes.AddRange(Diff(previous, current));
            }
            return result;
        }

        /// <summary>控えどうしを比べる。消えたものと増えたもので、大きさと更新日時が同じ組（1対1）は「名前・場所が変わった」とみなす。</summary>
        public static IReadOnlyList<FolderChange> Diff(FolderAuditSnapshot previous, FolderAuditSnapshot current)
        {
            var before = previous.Files.GroupBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var after = current.Files.GroupBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var removed = before.Values.Where(f => !after.ContainsKey(f.Path)).ToList();
            var added = after.Values.Where(f => !before.ContainsKey(f.Path)).ToList();
            var changes = new List<FolderChange>();
            foreach (var a in after.Values.Where(f => before.ContainsKey(f.Path)))
            {
                var b = before[a.Path];
                // Windowsでは大文字・小文字だけ違う名前は同じファイル。Explorerで大文字・小文字だけ変えた名前の変更は、綴りの違いで見分ける
                if (!string.Equals(a.Path, b.Path, StringComparison.Ordinal))
                    changes.Add(Change(FolderChangeKind.Moved, a.AnkenId, b.Path, a.Path, a));
                else if (a.Size != b.Size || a.WriteTicks != b.WriteTicks)
                    changes.Add(Change(FolderChangeKind.Modified, a.AnkenId, a.Path, a.Path, a));
            }
            var addedBySignature = added.GroupBy(Signature).ToDictionary(g => g.Key, g => g.ToList());
            var removedBySignature = removed.GroupBy(Signature).ToDictionary(g => g.Key, g => g.ToList());
            foreach (var pair in removedBySignature)
            {
                if (pair.Value.Count != 1 || !addedBySignature.TryGetValue(pair.Key, out var candidates) || candidates.Count != 1) continue;
                var from = pair.Value[0]; var to = candidates[0];
                changes.Add(Change(FolderChangeKind.Moved, to.AnkenId, from.Path, to.Path, to));
                removed.Remove(from); added.Remove(to);
            }
            changes.AddRange(added.Select(a => Change(FolderChangeKind.Added, a.AnkenId, "", a.Path, a)));
            changes.AddRange(removed.Select(r => Change(FolderChangeKind.Removed, r.AnkenId, r.Path, "", r)));
            return changes.OrderBy(c => c.Kind).ThenBy(c => c.NewPath.Length > 0 ? c.NewPath : c.OldPath, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>名前から、15個のフォルダのうち行き先の候補を推す。推せなければ空。</summary>
        public static (string Folder, string Reason) Suggest(string fileName)
        {
            var name = Path.GetFileNameWithoutExtension(fileName ?? "");
            var extension = (Path.GetExtension(fileName ?? "") ?? "").ToLowerInvariant();
            foreach (var hint in Hints)
            {
                var word = hint.Words.FirstOrDefault(w => name.IndexOf(w, StringComparison.Ordinal) >= 0);
                if (word != null) return (FolderNames.Subfolders[hint.Folder - 1], "名前に「" + word + "」を含む");
                if (hint.Extensions.Contains(extension)) return (FolderNames.Subfolders[hint.Folder - 1], "拡張子が" + extension);
            }
            return ("", "");
        }

        /// <summary>
        /// 品番フォルダの直下のファイルを、15個のフォルダのどれかへ移す。上書きはしない（同名があれば「 (2)」などを付ける）。
        /// 点検のあとに中身・場所が変わっていれば断る。移した先の完全パスを返す。
        /// </summary>
        public static string MoveMisplaced(string workspaceRoot, AnkenRecord anken, MisplacedFile file, string targetFolder)
        {
            if (anken == null || file == null) throw new ArgumentNullException(anken == null ? nameof(anken) : nameof(file));
            if (!FolderNames.Subfolders.Contains(targetFolder)) throw new ArgumentException("行き先は15個のフォルダから選んでください。");
            var root = Normalize(workspaceRoot);
            var ankenFolder = Normalize(Path.Combine(root, anken.FolderPath));
            var source = Normalize(file.FullPath);
            if (anken.Id != file.AnkenId || !IsUnder(root, ankenFolder)
                || !string.Equals(Path.GetDirectoryName(source), ankenFolder, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("この品番のフォルダの直下にあるファイルではありません。点検し直してください。");
            var info = new FileInfo(source);
            if (!info.Exists || info.Length != file.Size || info.LastWriteTimeUtc != file.LastWriteUtc)
                throw new InvalidOperationException("点検のあとでファイルが変わったか、なくなっています。点検し直してください。\r\n" + file.RelativePath);
            var targetDir = Path.Combine(ankenFolder, targetFolder);
            ProjectFolders.CheckNoLinks(root, targetDir);
            Directory.CreateDirectory(targetDir);
            var destination = FreeName(targetDir, info.Name);
            File.Move(source, destination);
            return destination;
        }

        /// <summary>控えを読む。無い・読めなければ null（初回とみなす）。</summary>
        public static FolderAuditSnapshot? Load(string path)
        {
            if (!File.Exists(path)) return null;
            try
            {
                using (var stream = File.OpenRead(path))
                    return (FolderAuditSnapshot?)Serializer().ReadObject(stream);
            }
            catch (SerializationException) { return null; }
            catch (InvalidCastException) { return null; }
        }

        /// <summary>控えを書く。途中で止まっても前の控えが壊れないよう、一時ファイルから置き換える。</summary>
        public static void Save(string path, FolderAuditSnapshot snapshot)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
            Directory.CreateDirectory(directory);
            var temporary = path + ".tmp";
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                Serializer().WriteObject(stream, snapshot);
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }

        /// <summary>アプリで移したファイルを、控えの中でも移しておく（次の点検で「名前・場所が変わった」と出さないため）。</summary>
        public static bool ReplacePath(FolderAuditSnapshot snapshot, string workspaceRoot, string oldFullPath, string newFullPath)
        {
            var root = Normalize(workspaceRoot);
            if (!string.Equals(Normalize(snapshot.WorkspaceRoot), root, StringComparison.OrdinalIgnoreCase)) return false;
            var oldRelative = Relative(root, Normalize(oldFullPath));
            var entry = snapshot.Files.FirstOrDefault(f => string.Equals(f.Path, oldRelative, StringComparison.OrdinalIgnoreCase));
            if (entry == null) return false;
            entry.Path = Relative(root, Normalize(newFullPath));
            return true;
        }

        private static DataContractJsonSerializer Serializer() => new DataContractJsonSerializer(typeof(FolderAuditSnapshot),
            new DataContractJsonSerializerSettings { MaxItemsInObjectGraph = MaxFiles * 6 + 100 });

        private static FolderChange Change(FolderChangeKind kind, long ankenId, string oldPath, string newPath, FolderAuditFile f) => new FolderChange
        {
            Kind = kind, AnkenId = ankenId, OldPath = oldPath, NewPath = newPath, Size = f.Size, LastWriteUtc = new DateTime(f.WriteTicks, DateTimeKind.Utc),
        };

        private static string Signature(FolderAuditFile f) => f.Size + ":" + f.WriteTicks;

        // 中のフォルダへ再帰する。リンクは辿らない。Officeの一時ファイル・Thumbs.db・desktop.iniは数えない。
        private static IEnumerable<string> Walk(string folder, List<string> skippedLinks, string root)
        {
            var pending = new Stack<string>();
            pending.Push(folder);
            while (pending.Count > 0)
            {
                var current = pending.Pop();
                string[] files, directories;
                try { files = Directory.GetFiles(current); directories = Directory.GetDirectories(current); }
                catch (UnauthorizedAccessException) { skippedLinks.Add(Relative(root, current) + "（読めない）"); continue; }
                foreach (var file in files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    var name = Path.GetFileName(file);
                    if (name.StartsWith("~$", StringComparison.Ordinal) || string.Equals(name, "Thumbs.db", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(name, "desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    if (IsLink(file)) { skippedLinks.Add(Relative(root, file)); continue; }
                    yield return file;
                }
                foreach (var directory in directories.OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
                {
                    if (IsLink(directory)) { skippedLinks.Add(Relative(root, directory)); continue; }
                    pending.Push(directory);
                }
            }
        }

        private static string FreeName(string directory, string fileName)
        {
            var candidate = Path.Combine(directory, fileName);
            var stem = Path.GetFileNameWithoutExtension(fileName);
            var extension = Path.GetExtension(fileName);
            for (var i = 2; File.Exists(candidate) || Directory.Exists(candidate); i++)
            {
                if (i > 999) throw new IOException("同じ名前のファイルが多すぎて、移す先の名前を決められません。");
                candidate = Path.Combine(directory, stem + " (" + i + ")" + extension);
            }
            return candidate;
        }

        private static bool IsLink(string path)
        {
            try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
            catch (IOException) { return false; }
        }

        // 末尾の区切りを外す。ただしドライブ直下（D:\）は「D:」にすると相対パス扱いになるので、区切りを残す
        private static string Normalize(string path)
        {
            var full = Path.GetFullPath(path);
            var trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var top = Path.GetPathRoot(full) ?? "";
            if (top.Length > 0 && string.Equals(trimmed, top.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                return top.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) ? top : top + Path.DirectorySeparatorChar;
            return trimmed;
        }

        private static string Prefix(string root) =>
            root.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) ? root : root + Path.DirectorySeparatorChar;

        private static bool IsUnder(string root, string full) =>
            full.StartsWith(Prefix(root), StringComparison.OrdinalIgnoreCase) && full.Length > Prefix(root).Length;

        private static string Relative(string root, string full) =>
            IsUnder(root, full) ? full.Substring(Prefix(root).Length) : full;

        /// <summary>fullからWork spaceの手前までをさかのぼり、最初に見つかったリンク（ジャンクションなど）を返す。無ければnull。</summary>
        private static string? LinkBetween(string root, string full)
        {
            var current = full;
            while (IsUnder(root, current))
            {
                if (IsLink(current)) return current;
                current = Path.GetDirectoryName(current) ?? "";
            }
            return null;
        }
    }
}
