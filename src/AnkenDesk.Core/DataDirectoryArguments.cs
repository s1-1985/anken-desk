using System;
using System.IO;

namespace AnkenDesk.Core
{
    /// <summary>復元コピーの明示起動。指定ミス時に既定データへ黙って接続しない。</summary>
    public static class DataDirectoryArguments
    {
        public static string Resolve(string[] args, string defaultDirectory)
        {
            if (args.Length == 0) return Path.GetFullPath(defaultDirectory);
            if (args.Length != 2 || args[0] != "--data-dir" || string.IsNullOrWhiteSpace(args[1]) || !Path.IsPathRooted(args[1]))
                throw new ArgumentException("別データで起動する場合は --data-dir と既存データフォルダの絶対パスを指定してください。");
            var candidate = args[1].Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
            var path = Path.GetFullPath(candidate);
            if (!string.Equals(Path.GetPathRoot(candidate), Path.GetPathRoot(path), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("ドライブ相対/ルート相対パスではなく絶対パスを指定してください。");
            DocumentStoreFiles.CheckAncestors(path);
            var db = Path.Combine(path, "anken.db"); DocumentStoreFiles.CheckAncestors(db);
            if (!Directory.Exists(path) || !File.Exists(db)) throw new InvalidDataException("指定した別データフォルダにanken.dbがありません。既定データには接続しません。");
            return path;
        }
    }
}
