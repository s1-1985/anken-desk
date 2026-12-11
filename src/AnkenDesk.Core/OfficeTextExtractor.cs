using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace AnkenDesk.Core
{
    /// <summary>Office文書から本文を取り出した結果。</summary>
    public sealed class OfficeTextResult
    {
        internal OfficeTextResult(string text, bool limited, bool unreadable)
        {
            Text = text;
            Limited = limited;
            Unreadable = unreadable;
        }

        /// <summary>取り出した本文。読めないときは空。</summary>
        public string Text { get; }

        /// <summary>文字数・展開量の上限で、途中までしか読んでいない。</summary>
        public bool Limited { get; }

        /// <summary>パスワード付き等で、本文を読めない（壊れているわけではない）。</summary>
        public bool Unreadable { get; }
    }

    /// <summary>
    /// Office Open XML（Word・Excel・PowerPointの2007以降の形式）から、検索用の本文をローカルで取り出す。
    /// 文書内のXMLを読むだけで、マクロ・外部参照・埋め込みオブジェクトの実行や取得はしない。外部通信・AIは使わない。
    /// 旧形式（doc/xls/ppt）とPDFは対象外。
    /// </summary>
    public static class OfficeTextExtractor
    {
        /// <summary>本文を読む元ファイルの大きさの上限。</summary>
        public const long MaxFileBytes = 20L * 1024 * 1024;

        // 展開後のXMLの合計の上限。圧縮率の極端なファイル（zip爆弾）で止まらないようにする。
        private const long MaxExpandedBytes = 64L * 1024 * 1024;
        private const int MaxEntries = 5000;

        private static readonly string[] WordExtensions = { ".docx", ".docm" };
        private static readonly string[] ExcelExtensions = { ".xlsx", ".xlsm" };
        private static readonly string[] PowerPointExtensions = { ".pptx", ".pptm" };

        // 移行期（Transitional）と厳格（Strict）の両方の名前空間を受け付ける。
        private static readonly string[] WordNs = { "http://schemas.openxmlformats.org/wordprocessingml/2006/main", "http://purl.oclc.org/ooxml/wordprocessingml/main" };
        private static readonly string[] SheetNs = { "http://schemas.openxmlformats.org/spreadsheetml/2006/main", "http://purl.oclc.org/ooxml/spreadsheetml/main" };
        private static readonly string[] DrawingNs = { "http://schemas.openxmlformats.org/drawingml/2006/main", "http://purl.oclc.org/ooxml/drawingml/main" };

        /// <summary>この拡張子の本文を読めるか。</summary>
        public static bool IsSupported(string extension)
        {
            var e = (extension ?? "").ToLowerInvariant();
            return WordExtensions.Contains(e) || ExcelExtensions.Contains(e) || PowerPointExtensions.Contains(e);
        }

        /// <summary>
        /// 本文を取り出す。<paramref name="maxChars"/>を超えた分は読まず、<see cref="OfficeTextResult.Limited"/>を立てる。
        /// パスワード付き（暗号化された文書）は<see cref="OfficeTextResult.Unreadable"/>を返す。
        /// 壊れた文書や、DTDを含むXMLは<see cref="InvalidDataException"/>を投げる。
        /// </summary>
        public static OfficeTextResult Extract(Stream source, string extension, int maxChars)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (maxChars < 1) throw new ArgumentOutOfRangeException(nameof(maxChars));
            var e = (extension ?? "").ToLowerInvariant();
            if (!IsSupported(e)) throw new ArgumentException("Office文書の拡張子ではありません。", nameof(extension));
            if (!source.CanSeek) throw new ArgumentException("位置を移動できるストリームが必要です。", nameof(source));

            // 暗号化されたOffice文書は、ZIPではなく複合ファイル形式（先頭がD0 CF 11 E0）になる。
            var head = new byte[4];
            var read = source.Read(head, 0, 4);
            source.Position = 0;
            if (read == 4 && head[0] == 0xD0 && head[1] == 0xCF && head[2] == 0x11 && head[3] == 0xE0)
            {
                return new OfficeTextResult("", false, true);
            }

            try
            {
                using (var zip = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true))
                {
                    if (zip.Entries.Count > MaxEntries)
                    {
                        throw new InvalidDataException("Office文書の中身が多すぎます。");
                    }

                    var reader = new PartReader(zip, maxChars);
                    if (WordExtensions.Contains(e)) ReadWord(reader);
                    else if (ExcelExtensions.Contains(e)) ReadExcel(reader);
                    else ReadPowerPoint(reader);
                    return new OfficeTextResult(reader.Text, reader.Limited, false);
                }
            }
            catch (XmlException ex)
            {
                throw new InvalidDataException("Office文書のXMLを読めません: " + ex.Message, ex);
            }
            catch (NotSupportedException ex)
            {
                throw new InvalidDataException("Office文書の圧縮形式に対応していません: " + ex.Message, ex);
            }
        }

        // ---- Word ----

        private static void ReadWord(PartReader r)
        {
            if (!r.Has("word/document.xml")) throw new InvalidDataException("Word文書の本文が見つかりません。");
            r.Read("word/document.xml", x => WordPart(x, r));
            foreach (var name in r.Numbered("word/header", ".xml").Concat(r.Numbered("word/footer", ".xml")))
            {
                r.Read(name, x => WordPart(x, r));
            }

            foreach (var name in new[] { "word/footnotes.xml", "word/endnotes.xml", "word/comments.xml" })
            {
                r.Read(name, x => WordPart(x, r));
            }
        }

        // 要素の中身はテキスト節点として受け取る（ReadElementContentAsStringは次の節点まで進み、直後の要素を読み飛ばすため使わない）。
        private static void WordPart(XmlReader x, PartReader r)
        {
            var inText = false;
            while (!r.Full && x.Read())
            {
                if (IsText(x))
                {
                    if (inText) r.AppendNode(x);
                    continue;
                }

                if (!WordNs.Contains(x.NamespaceURI)) continue;
                if (x.NodeType == XmlNodeType.Element)
                {
                    switch (x.LocalName)
                    {
                        case "t": inText = !x.IsEmptyElement; break; // 削除済みの変更履歴（delText）は読まない
                        case "tab": r.Append("\t"); break;
                        case "br":
                        case "cr": r.Append("\n"); break;
                    }
                }
                else if (x.NodeType == XmlNodeType.EndElement)
                {
                    if (x.LocalName == "t") inText = false;
                    else if (x.LocalName == "p") r.Append("\n");
                }
            }
        }

        // ---- Excel ----

        private static void ReadExcel(PartReader r)
        {
            var shared = new List<string>();
            r.Read("xl/sharedStrings.xml", x => SharedStrings(x, shared, r));
            r.Read("xl/workbook.xml", x => SheetNames(x, r));
            var sheets = r.Numbered("xl/worksheets/sheet", ".xml").ToList();
            if (sheets.Count == 0) throw new InvalidDataException("Excel文書のシートが見つかりません。");
            foreach (var name in sheets)
            {
                r.Read(name, x => Sheet(x, shared, r));
            }
        }

        private static void SharedStrings(XmlReader x, List<string> shared, PartReader r)
        {
            // 共有文字列は本文の上限とは別に、メモリを守るための合計上限を持つ。超えた分は読まず、該当セルは空として扱う。
            var budget = (long)r.MaxChars * 4;
            StringBuilder? current = null;
            var inText = false;
            var phonetic = 0;
            while (x.Read())
            {
                if (IsText(x))
                {
                    if (inText && phonetic == 0 && current != null)
                    {
                        budget -= ReadNode(x, current, budget);
                        if (budget < 0) throw new LimitReachedException();
                    }

                    continue;
                }

                if (!SheetNs.Contains(x.NamespaceURI)) continue;
                if (x.NodeType == XmlNodeType.Element)
                {
                    switch (x.LocalName)
                    {
                        case "si":
                            if (x.IsEmptyElement) shared.Add("");
                            else current = new StringBuilder();
                            break;
                        case "rPh":
                            if (!x.IsEmptyElement) phonetic++; // ふりがなは本文ではないので読まない
                            break;
                        case "t":
                            inText = !x.IsEmptyElement;
                            break;
                    }
                }
                else if (x.NodeType == XmlNodeType.EndElement)
                {
                    switch (x.LocalName)
                    {
                        case "t": inText = false; break;
                        case "rPh": phonetic--; break;
                        case "si":
                            shared.Add(current?.ToString() ?? "");
                            current = null;
                            break;
                    }
                }
            }
        }

        private static void SheetNames(XmlReader x, PartReader r)
        {
            while (!r.Full && x.Read())
            {
                if (x.NodeType == XmlNodeType.Element && x.LocalName == "sheet" && SheetNs.Contains(x.NamespaceURI))
                {
                    r.Append(x.GetAttribute("name") ?? "");
                    r.Append("\n");
                }
            }
        }

        private static void Sheet(XmlReader x, List<string> shared, PartReader r)
        {
            string? type = null;
            StringBuilder? value = null;
            var inInline = false;
            var inText = false;
            var phonetic = 0;
            var cellsInRow = 0;
            while (!r.Full && x.Read())
            {
                if (IsText(x))
                {
                    if (value != null) ReadNode(x, value, r.MaxChars - value.Length);
                    else if (inInline && inText && phonetic == 0) r.AppendNode(x);
                    continue;
                }

                if (!SheetNs.Contains(x.NamespaceURI)) continue;
                if (x.NodeType == XmlNodeType.Element)
                {
                    switch (x.LocalName)
                    {
                        case "row":
                            cellsInRow = 0;
                            break;
                        case "c":
                            type = x.GetAttribute("t");
                            if (cellsInRow++ > 0) r.Append("\t");
                            break;
                        case "is":
                            inInline = !x.IsEmptyElement;
                            break;
                        case "rPh":
                            if (!x.IsEmptyElement) phonetic++;
                            break;
                        case "t":
                            inText = !x.IsEmptyElement;
                            break;
                        case "v":
                            if (!x.IsEmptyElement) value = new StringBuilder();
                            break;
                    }
                }
                else if (x.NodeType == XmlNodeType.EndElement)
                {
                    switch (x.LocalName)
                    {
                        case "row": r.Append("\n"); break;
                        case "is": inInline = false; break;
                        case "t": inText = false; break;
                        case "rPh": phonetic--; break;
                        case "v":
                            AppendCellValue(r, type, value?.ToString() ?? "", shared);
                            value = null;
                            break;
                    }
                }
            }
        }

        private static void AppendCellValue(PartReader r, string? type, string value, List<string> shared)
        {
            if (type == "s")
            {
                if (int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var index) && index < shared.Count)
                {
                    r.Append(shared[index]);
                }
            }
            else if (type != "e" && type != "b")
            {
                r.Append(value); // 数値・数式の文字列結果。品番が数値で入っている場合も探せる
            }
        }

        // ---- PowerPoint ----

        private static void ReadPowerPoint(PartReader r)
        {
            var slides = r.Numbered("ppt/slides/slide", ".xml").ToList();
            if (slides.Count == 0) throw new InvalidDataException("PowerPoint文書のスライドが見つかりません。");
            foreach (var name in slides.Concat(r.Numbered("ppt/notesSlides/notesSlide", ".xml")))
            {
                r.Read(name, x => Drawing(x, r));
            }
        }

        private static void Drawing(XmlReader x, PartReader r)
        {
            var inText = false;
            while (!r.Full && x.Read())
            {
                if (IsText(x))
                {
                    if (inText) r.AppendNode(x);
                    continue;
                }

                if (!DrawingNs.Contains(x.NamespaceURI)) continue;
                if (x.NodeType == XmlNodeType.Element)
                {
                    if (x.LocalName == "t") inText = !x.IsEmptyElement;
                    else if (x.LocalName == "br") r.Append("\n");
                }
                else if (x.NodeType == XmlNodeType.EndElement)
                {
                    if (x.LocalName == "t") inText = false;
                    else if (x.LocalName == "p") r.Append("\n");
                }
            }
        }

        /// <summary>テキスト節点を、上限+1文字まで少しずつ読んで足す。読んだ文字数を返す。</summary>
        private static int ReadNode(XmlReader x, StringBuilder target, long room)
        {
            var total = 0;
            if (!x.CanReadValueChunk)
            {
                var value = x.Value;
                var take = (int)Math.Min(value.Length, Math.Max(0, room) + 1);
                target.Append(value, 0, take);
                return take;
            }

            var buffer = new char[4096];
            int n;
            while (total <= room && (n = x.ReadValueChunk(buffer, 0, buffer.Length)) > 0)
            {
                target.Append(buffer, 0, n);
                total += n;
            }

            return total;
        }

        private static bool IsText(XmlReader x) =>
            x.NodeType == XmlNodeType.Text || x.NodeType == XmlNodeType.CDATA
            || x.NodeType == XmlNodeType.Whitespace || x.NodeType == XmlNodeType.SignificantWhitespace;

        // ---- 共通 ----

        private sealed class LimitReachedException : Exception
        {
        }

        /// <summary>ZIP内のXMLを、合計の展開量と文字数の上限つきで読む。</summary>
        private sealed class PartReader
        {
            private static readonly XmlReaderSettings Settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, // 外部実体・実体展開を受け付けない
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
                CloseInput = false,
            };

            private readonly Dictionary<string, ZipArchiveEntry> _entries;
            private readonly StringBuilder _text = new StringBuilder();
            private long _expanded;

            public PartReader(ZipArchive zip, int maxChars)
            {
                MaxChars = maxChars;
                _entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in zip.Entries)
                {
                    var name = entry.FullName.Replace('\\', '/').TrimStart('/');
                    if (!_entries.ContainsKey(name)) _entries.Add(name, entry);
                }
            }

            public int MaxChars { get; }

            /// <summary>どこかを上限で読み切れなかった。</summary>
            public bool Limited { get; private set; }

            /// <summary>本文が文字数の上限に達し、これ以上は読まない。</summary>
            public bool Full { get; private set; }

            public string Text => _text.Length > MaxChars ? _text.ToString(0, MaxChars) : _text.ToString();

            public bool Has(string name) => _entries.ContainsKey(name);

            /// <summary>「接頭辞＋番号＋拡張子」の部品を、番号の小さい順に返す（sheet2.xmlをsheet10.xmlより先に）。</summary>
            public IEnumerable<string> Numbered(string prefix, string suffix)
            {
                var pattern = new Regex("^" + Regex.Escape(prefix) + "([0-9]{1,6})" + Regex.Escape(suffix) + "$", RegexOptions.IgnoreCase);
                return _entries.Keys
                    .Select(k => new { Name = k, Match = pattern.Match(k) })
                    .Where(m => m.Match.Success)
                    .OrderBy(m => int.Parse(m.Match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))
                    .Select(m => m.Name)
                    .ToList();
            }

            public void Append(string value)
            {
                if (Full || string.IsNullOrEmpty(value)) return;
                _text.Append(value);
                if (_text.Length > MaxChars)
                {
                    Full = true;
                    Limited = true;
                }
            }

            /// <summary>テキスト節点を、本文の上限まで少しずつ読む。巨大な節点を丸ごとメモリに載せない。</summary>
            public void AppendNode(XmlReader x)
            {
                if (Full) return;
                ReadNode(x, _text, MaxChars - _text.Length);
                if (_text.Length > MaxChars)
                {
                    Full = true;
                    Limited = true;
                }
            }

            public void Read(string name, Action<XmlReader> read)
            {
                if (Full) return;
                if (!_entries.TryGetValue(name, out var entry)) return;
                using (var raw = entry.Open())
                using (var bounded = new BoundedStream(raw, MaxExpandedBytes - _expanded))
                using (var xml = XmlReader.Create(bounded, Settings))
                {
                    try
                    {
                        read(xml);
                    }
                    catch (LimitReachedException)
                    {
                        Limited = true;
                    }
                    catch (XmlException) when (bounded.Exhausted)
                    {
                        Limited = true; // 展開量の上限で途中までしか読めなかった
                    }
                    finally
                    {
                        _expanded += bounded.Consumed;
                        if (bounded.Exhausted) Limited = true;
                    }
                }
            }
        }

        /// <summary>読み出せる量に上限を設けたストリーム。上限に達したら、それ以上は返さない。</summary>
        private sealed class BoundedStream : Stream
        {
            private readonly Stream _inner;
            private readonly long _limit;

            public BoundedStream(Stream inner, long limit)
            {
                _inner = inner;
                _limit = Math.Max(0, limit);
            }

            public long Consumed { get; private set; }

            public bool Exhausted { get; private set; }

            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => false;

            public override long Length => throw new NotSupportedException();

            public override long Position
            {
                get => Consumed;
                set => throw new NotSupportedException();
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                var remaining = _limit - Consumed;
                if (remaining <= 0)
                {
                    // 上限ちょうどで終わったのか、まだ続きがあるのかを確かめる。
                    if (!Exhausted && _inner.ReadByte() >= 0) Exhausted = true;
                    return 0;
                }

                var n = _inner.Read(buffer, offset, (int)Math.Min(count, remaining));
                Consumed += n;
                return n;
            }

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
