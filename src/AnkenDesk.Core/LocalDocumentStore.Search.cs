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
        private static readonly string[] TextExtensions = { ".txt", ".md", ".csv", ".log", ".eml" };

        /// <summary>
        /// ローカル本文検索。テキスト（UTF-8・BOM付きUTF-16・Shift-JIS）、Word・Excel・PowerPoint（2007以降の形式）、PDF（文字を持つもの）の本文を読む。
        /// 旧Office形式・パスワード付き文書・暗号化PDF・拡張子だけPDFのファイルはファイル名だけで照合する。画像だけのPDFは文字を持たないので本文では当たらない。AI・外部送信・OCRは行わない。
        /// </summary>
        public DocumentTextSearchResult SearchText(string query, int maxHits = 200, int maxChars = 131072)
        {
            var words = (query ?? "").Split(new[] { ' ', '　', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || query!.Length > 1000) throw new ArgumentException("検索語を1〜1000文字で入力してください。");
            if (maxHits < 1 || maxHits > 1000 || maxChars < 1 || maxChars > 1048576) throw new ArgumentOutOfRangeException(nameof(maxHits));
            using (_files.Lock())
            {
                var result = new DocumentTextSearchResult();
                var bodies = new Dictionary<string, string>();
                var office = new Dictionary<string, OfficeTextResult>();
                foreach (var receipt in ReadReceipts())
                {
                    try
                    {
                        var text = "";
                        var extension = Path.GetExtension(receipt.OriginalName).ToLowerInvariant();
                        var isText = TextExtensions.Contains(extension);
                        var isOffice = OfficeTextExtractor.IsSupported(extension);
                        var isPdf = extension == ".pdf";
                        if (isText && receipt.Size <= 1048576)
                        {
                            if (!bodies.TryGetValue("text:" + receipt.Hash, out text))
                            {
                                VerifyObject(receipt);
                                // 文字コードはBOM→UTF-8→Shift-JISの順に、不正なバイトを許さずに判別する（1MiB以下なので全体を読む）。
                                var decoded = TextFileDecoder.Read(_files.PathOf(ObjectPath(receipt)), 1048576).Text;
                                if (decoded.Length > maxChars) result.Limited++;
                                text = decoded.Length > maxChars ? decoded.Substring(0, maxChars) : decoded;
                                if (text.IndexOf('\0') >= 0) throw new InvalidDataException("テキストとして扱えない内容です。");
                                bodies.Add("text:" + receipt.Hash, text);
                            }
                        }
                        else if (isOffice && receipt.Size <= OfficeTextExtractor.MaxFileBytes)
                        {
                            var key = extension + ":" + receipt.Hash;
                            if (!office.TryGetValue(key, out var extracted))
                            {
                                VerifyObject(receipt);
                                using (var stream = new FileStream(_files.PathOf(ObjectPath(receipt)), FileMode.Open, FileAccess.Read, FileShare.Read))
                                    extracted = OfficeTextExtractor.Extract(stream, extension, maxChars);
                                office.Add(key, extracted);
                            }
                            if (extracted.Limited) result.Limited++;
                            if (extracted.Unreadable) result.FilenameOnly++; // パスワード付き等。壊れてはいないので、エラーにはしない
                            text = extracted.Text;
                        }
                        else if (isPdf && receipt.Size <= PdfTextExtractor.MaxFileBytes)
                        {
                            var key = "pdf:" + receipt.Hash;
                            if (!office.TryGetValue(key, out var extracted))
                            {
                                VerifyObject(receipt);
                                using (var stream = new FileStream(_files.PathOf(ObjectPath(receipt)), FileMode.Open, FileAccess.Read, FileShare.Read))
                                    extracted = PdfTextExtractor.Extract(stream, maxChars);
                                office.Add(key, extracted);
                            }
                            if (extracted.Limited) result.Limited++;
                            // 暗号化・PDFでない中身・文字を持たない（スキャン画像だけ等）PDFは、本文を検索できていないのでファイル名のみに数える。エラーにはしない
                            if (extracted.Unreadable || string.IsNullOrWhiteSpace(extracted.Text)) result.FilenameOnly++;
                            text = extracted.Text;
                        }
                        else { result.FilenameOnly++; if (receipt.Size > (isOffice ? OfficeTextExtractor.MaxFileBytes : isPdf ? PdfTextExtractor.MaxFileBytes : 1048576)) result.Limited++; }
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
