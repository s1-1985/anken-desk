using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AnkenDesk.Core
{
    public sealed class DocumentTextHit
    {
        public string ReceiptId { get; internal set; } = "";
        public string Snippet { get; internal set; } = "";
    }
    public sealed class DocumentTextSearchResult
    {
        public List<DocumentTextHit> Hits { get; } = new List<DocumentTextHit>();
        public List<string> Errors { get; } = new List<string>();
        public int FilenameOnly { get; internal set; }
        public int Limited { get; internal set; }
        public bool HitLimitReached { get; internal set; }
    }
    public sealed partial class LocalDocumentStore
    {
        /// <summary>UTF-8/BOM付きUTF-16のローカル検索。PDF/Office解析・AI・外部送信は行わない。</summary>
        public DocumentTextSearchResult SearchText(string query, int maxHits = 200, int maxChars = 131072)
        {
            var words = (query ?? "").Split(new[] { ' ', '　', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || query!.Length > 1000) throw new ArgumentException("検索語を1〜1000文字で入力してください。");
            if (maxHits < 1 || maxHits > 1000 || maxChars < 1 || maxChars > 1048576) throw new ArgumentOutOfRangeException(nameof(maxHits));
            using (_files.Lock())
            {
                var result = new DocumentTextSearchResult();
                var bodies = new Dictionary<string, string>();
                foreach (var receipt in ReadReceipts())
                {
                    try
                    {
                        var text = "";
                        var extension = Path.GetExtension(receipt.OriginalName).ToLowerInvariant();
                        if (new[] { ".txt", ".md", ".csv", ".log", ".eml" }.Contains(extension) && receipt.Size <= 1048576)
                        {
                            if (!bodies.TryGetValue(receipt.Hash, out text))
                            {
                                VerifyObject(receipt);
                                using (var reader = new StreamReader(_files.PathOf(ObjectPath(receipt)), new UTF8Encoding(false, true), true))
                                {
                                    var chars = new char[maxChars + 1]; var count = reader.ReadBlock(chars, 0, chars.Length);
                                    if (count > maxChars) result.Limited++;
                                    text = new string(chars, 0, Math.Min(count, maxChars));
                                    if (text.IndexOf('\0') >= 0) throw new InvalidDataException("テキストとして扱えない内容です。");
                                }
                                bodies.Add(receipt.Hash, text);
                            }
                        }
                        else { result.FilenameOnly++; if (receipt.Size > 1048576) result.Limited++; }
                        var combined = receipt.OriginalName + "\n" + text;
                        if (!words.All(w => combined.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                        var at = combined.IndexOf(words[0], StringComparison.OrdinalIgnoreCase);
                        var start = Math.Max(0, at - 40);
                        var snippet = combined.Substring(start, Math.Min(180, combined.Length - start)).Replace('\r', ' ').Replace('\n', ' ');
                        result.Hits.Add(new DocumentTextHit { ReceiptId = receipt.Id, Snippet = snippet });
                        if (result.Hits.Count >= maxHits) { result.HitLimitReached = true; break; }
                    }
                    catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is DecoderFallbackException)
                    { result.Errors.Add(receipt.OriginalName + ": " + ex.Message); }
                }
                return result;
            }
        }
    }
}
