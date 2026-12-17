using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace AnkenDesk.Core
{
    /// <summary>ローカル原本保管専用。外部入力の相対パスを無検証で使わない。</summary>
    internal sealed class DocumentStoreFiles
    {
        public string Root { get; }
        public DocumentStoreFiles(string root)
        {
            Root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (Root.Length == 0 || !Directory.Exists(Root)) throw new DirectoryNotFoundException("資料保管ルートがありません。");
            CheckAncestors(Root);
        }

        public string PathOf(string relative)
        {
            var parts = relative.Replace('\\', '/').Split('/');
            if (parts.Any(p => p == "." || p == ".." || !Sanitizer.IsValidName(p)))
                throw new InvalidDataException("保管ルート外や不正なパスは指定できません。");
            var full = Path.GetFullPath(Path.Combine(Root, Path.Combine(parts)));
            if (!full.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || full.Length > Sanitizer.MaxPathLength)
                throw new InvalidDataException("保存先が保管ルート外、または長すぎます。");
            CheckAncestors(full);
            return full;
        }

        public void MakeDirectory(string relative) => Directory.CreateDirectory(PathOf(relative));
        /// <summary>保管庫の鍵を待つ上限。裏のメール追跡が1ファイルをコピーしている間、画面の操作はこの時間まで待つ。</summary>
        public static TimeSpan LockWait { get; set; } = TimeSpan.FromSeconds(15);

        /// <summary>
        /// 保管庫を1つの処理だけが使う鍵。ほかの処理（裏のメール追跡など）が使っている間は、少し待ってから取り直す。
        /// 待っても取れなければ、使用中であることを伝える。
        /// </summary>
        public FileStream Lock()
        {
            var path = PathOf("保管.lock");
            var started = DateTime.UtcNow;
            while (true)
            {
                try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException ex) when (!(ex is FileNotFoundException) && !(ex is DirectoryNotFoundException) && !(ex is PathTooLongException))
                {
                    if (DateTime.UtcNow - started >= LockWait)
                        throw new IOException("資料の保管庫を別の処理（メール追跡など）が使用中です。しばらくしてから、もう一度操作してください。", ex);
                    System.Threading.Thread.Sleep(100);
                }
            }
        }

        public T Read<T>(string relative)
        {
            var path = PathOf(relative);
            if (new FileInfo(path).Length > 1024 * 1024) throw new InvalidDataException("記録ファイルが大きすぎます。");
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var value = new DataContractJsonSerializer(typeof(T)).ReadObject(stream);
                if (!(value is T result)) throw new InvalidDataException("記録ファイルが空か、形式が不正です。");
                return result;
            }
        }

        public void WriteNew<T>(string relative, T value)
        {
            using (var stream = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(T)).WriteObject(stream, value);
                WriteBytes(relative, stream.ToArray(), false);
            }
        }

        // 表示MDは派生データ。本人が編集したものを上書きしない。
        public void WriteView(string relative, string content)
        {
            var bytes = new UTF8Encoding(false).GetBytes(content);
            var expected = Hash(bytes);
            var path = PathOf(relative);
            var guard = relative + ".sha256";
            var guardPath = PathOf(guard);
            if (File.Exists(path))
            {
                var actual = HashFile(path);
                if (actual == expected)
                {
                    WriteBytes(guard, Encoding.ASCII.GetBytes(expected), true);
                    return;
                }
                if (!File.Exists(guardPath) || File.ReadAllText(guardPath) != actual)
                    throw new InvalidDataException("手動変更された表示ファイルを保護しました: " + relative);
            }
            WriteBytes(relative, bytes, File.Exists(path));
            WriteBytes(guard, Encoding.ASCII.GetBytes(expected), true);
        }

        private void WriteBytes(string relative, byte[] bytes, bool replace)
        {
            var path = PathOf(relative);
            var tempRelative = relative + "." + Guid.NewGuid().ToString("N") + ".tmp";
            var temporary = PathOf(tempRelative);
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
                if (replace && File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    try { File.Delete(temporary); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        public static string HashFile(string path, System.Threading.CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var sha = SHA256.Create())
            {
                if (!cancellation.CanBeCanceled) return Hex(sha.ComputeHash(stream));
                var buffer = new byte[81920];
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) != 0)
                {
                    cancellation.ThrowIfCancellationRequested();
                    sha.TransformBlock(buffer, 0, read, null, 0);
                }
                cancellation.ThrowIfCancellationRequested();
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                return Hex(sha.Hash!);
            }
        }
        private static string Hash(byte[] bytes)
        { using (var sha = SHA256.Create()) return Hex(sha.ComputeHash(bytes)); }
        private static string Hex(byte[] bytes) => string.Concat(bytes.Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));

        public static void CheckAncestors(string path)
        {
            for (var current = path; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
            {
                try
                {
                    if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidDataException("リンク/再解析ポイントを経由する保管先は使えません。");
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
        }
    }
}
