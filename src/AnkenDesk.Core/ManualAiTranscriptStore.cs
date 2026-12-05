using System;
using System.IO;
using System.Text;

namespace AnkenDesk.Core
{
    /// <summary>利用者が指定した保存先へ新規保存する。既存ファイルは変更しない。</summary>
    public static class ManualAiTranscriptStore
    {
        public static void SaveNew(string path, ManualAiExchange exchange, string response, DateTimeOffset recordedAt)
        {
            if (exchange == null) throw new ArgumentNullException(nameof(exchange));
            var transcript = exchange.Transcript(response, recordedAt);
            var destination = Path.GetFullPath(path);
            var temporary = Path.Combine(Path.GetDirectoryName(destination)!, ".anken-ai-" + Guid.NewGuid().ToString("N") + ".tmp");
            var created = false;
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                {
                    created = true;
                    using (var writer = new StreamWriter(stream, new UTF8Encoding(false), 1024, true))
                    {
                        writer.Write(transcript);
                        writer.Flush();
                    }
                    stream.Flush(true);
                }
                // 同じディレクトリ内で、完成したファイルだけを公開。保存先が既存なら失敗する。
                File.Move(temporary, destination);
            }
            finally
            {
                if (created && File.Exists(temporary))
                {
                    try { File.Delete(temporary); }
                    catch (IOException) { /* 他プロセス等が掴んだ場合、保存エラーを上書きしない。 */ }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }
    }
}
