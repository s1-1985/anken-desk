using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace AnkenDesk.Core
{
    /// <summary>
    /// 営業案件のフォルダ（DECISIONS.md 05、PROJECT_FOLDERS.md）。
    /// 場所は「Work space＼_営業案件＼会社＼YYYYMMDD　案件名」。中の案件は、親の案件のフォルダの中に作る。
    /// 中に作るフォルダは、案件の種類ごとの雛形で決める（自分で登録する）。フォルダは本人が作ると決めたときだけ作る。
    /// 品番の見積のフォルダ（FolderNames.Subfolders の15個）とは別のもので、そちらは変えない。
    /// </summary>
    public static class ProjectFolders
    {
        /// <summary>営業案件のフォルダをまとめる、Work space直下のフォルダ。「_」で始めて、得意先・種別のフォルダより前に並べる。</summary>
        public const string Root = "_営業案件";

        public const int MaxTemplateFolders = 30;
        public const int MaxFolderNameLength = 100;

        /// <summary>雛形（1行に1つのフォルダ名）を読む。空行は飛ばす。使えない名前・重複・多すぎは拒否する。</summary>
        public static IReadOnlyList<string> ParseTemplate(string? text)
        {
            var result = new List<string>();
            var lines = (text ?? "").Replace("\r\n", "\n").Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var name = lines[i].Trim();
                if (name.Length == 0) continue;
                CheckFolderName(name, (i + 1) + "行目");
                if (result.Any(r => string.Equals(r, name, StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException((i + 1) + "行目の「" + name + "」は、同じ名前が上にあります。");
                result.Add(name);
            }

            if (result.Count > MaxTemplateFolders) throw new ArgumentException("雛形のフォルダは" + MaxTemplateFolders + "個までにしてください。");
            return result;
        }

        /// <summary>フォルダ名として使えるか確かめる（使えない文字・予約名・長さ）。使えなければ ArgumentException。</summary>
        public static void CheckFolderName(string? name, string where)
        {
            var trimmed = (name ?? "").Trim();
            if (trimmed.Length == 0) throw new ArgumentException(where + "：フォルダ名が空です。");
            if (trimmed.Length > MaxFolderNameLength) throw new ArgumentException(where + "：フォルダ名は" + MaxFolderNameLength + "文字以内にしてください。");
            if (!Sanitizer.IsValidName(trimmed) || trimmed == "." || trimmed == "..")
                throw new ArgumentException(where + "：「" + trimmed + "」はフォルダ名に使えない文字を含みます（\\ / : * ? \" < > | など）。");
        }

        /// <summary>案件のフォルダ名「YYYYMMDD　案件名」。日付は案件を登録した日。使えない文字は「_」に置き換える。</summary>
        public static string FolderName(SalesProject project)
            => project.CreatedAt.LocalDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + FolderNames.Separator + Sanitizer.FileName(project.Name);

        /// <summary>
        /// 案件のフォルダの場所（Work spaceからの相対パス）を決める。
        /// 一番上の案件は「_営業案件＼会社＼…」、中の案件は親の案件のフォルダの中。決められなければ InvalidOperationException。
        /// </summary>
        public static string PlanRelativePath(SalesProject project, SalesProject? parent)
        {
            if (project.ParentId.HasValue)
            {
                if (parent == null || parent.Id != project.ParentId.Value) throw new InvalidOperationException("親の案件が見つかりません。");
                if (parent.FolderPath.Length == 0) throw new InvalidOperationException("先に親の案件「" + parent.Name + "」のフォルダを作ってください。");
                return Path.Combine(parent.FolderPath, FolderName(project));
            }

            if (!project.CustomerId.HasValue || project.CustomerName.Trim().Length == 0)
                throw new InvalidOperationException("先に案件の得意先を設定してください（フォルダは得意先ごとに分けて作ります）。");
            return Path.Combine(Root, Sanitizer.FileName(project.CustomerName), FolderName(project));
        }

        /// <summary>相対パスをWork spaceの中のフルパスにする。Work spaceの外を指すものは拒否する。</summary>
        public static string FullPath(string workspaceRoot, string relativePath)
        {
            if (string.IsNullOrWhiteSpace(workspaceRoot)) throw new InvalidOperationException("Work spaceの場所が設定されていません。");
            if (Path.IsPathRooted(relativePath)) throw new InvalidOperationException("フォルダの場所が正しくありません。");
            var prefix = WorkspacePrefix(workspaceRoot);
            var full = Path.GetFullPath(Path.Combine(prefix, relativePath));
            RequireWorkspaceDescendant(prefix, full);
            return full;
        }

        /// <summary>
        /// Work spaceの中で、作る場所までの途中にリンク（ジャンクション・シンボリックリンクなど）があれば拒否する。
        /// リンクを通ると、記録上はWork spaceの中でも、実際には外にフォルダができるため。
        /// Work space自体とその上は、設定で選んだ場所なので確かめない。
        /// </summary>
        public static void CheckNoLinks(string workspaceRoot, string fullPath)
        {
            var prefix = WorkspacePrefix(workspaceRoot);
            var current = Path.GetFullPath(fullPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            RequireWorkspaceDescendant(prefix, current);
            while (current.Length > prefix.Length)
            {
                FileAttributes attributes;
                try { attributes = File.GetAttributes(current); }
                catch (FileNotFoundException) { attributes = 0; }
                catch (DirectoryNotFoundException) { attributes = 0; }
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("途中にリンク（ジャンクションなど）があるため、フォルダを作れません。\r\n" + current);
                current = Path.GetDirectoryName(current) ?? "";
            }
        }

        // ドライブ直下でも区切りを付けておく。D: はドライブのカレントディレクトリを指す。
        private static string WorkspacePrefix(string workspaceRoot)
            => Path.GetFullPath(workspaceRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;

        private static void RequireWorkspaceDescendant(string prefix, string fullPath)
        {
            if (fullPath.Length <= prefix.Length || !fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Work spaceの外にはフォルダを作れません。");
        }
    }

    /// <summary>フォルダを作る前に確認画面で見せる内容。</summary>
    public sealed class ProjectFolderPlan
    {
        public Guid ProjectId { get; internal set; }
        public string RelativePath { get; internal set; } = "";
        public string FullPath { get; internal set; } = "";

        /// <summary>同じ場所にフォルダが既にある（どの案件も使っていない）。作らずにそのまま使う。</summary>
        public bool AlreadyExists { get; internal set; }

        /// <summary>中に作るフォルダ（種類の雛形）。既にあるものは作らない。</summary>
        public IReadOnlyList<string> Subfolders { get; internal set; } = new List<string>();
    }
}
