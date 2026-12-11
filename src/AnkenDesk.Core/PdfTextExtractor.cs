using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AnkenDesk.Core
{
    /// <summary>
    /// PDFから、検索用の文字をローカルで取り出す。外部ライブラリ・AI・外部通信は使わない。
    /// 対象：ページの文字（ToUnicode対応表、Shift-JIS・UCS-2系の日本語CMap、欧文の1バイト文字）、フォームXObject内の文字。
    /// 対象外：画像だけのPDF（スキャン。文字が無いので空になる）、暗号化PDF、ToUnicodeの無い埋め込みCIDフォント（対応表が無いため読めない）。
    /// 文書内のJavaScript・埋め込みファイル・リンク先は実行・取得しない。
    /// </summary>
    public static class PdfTextExtractor
    {
        /// <summary>本文を読む元ファイルの大きさの上限。</summary>
        public const long MaxFileBytes = 30L * 1024 * 1024;

        // 展開後のストリームの合計の上限（圧縮率の極端なファイルで止まらないように）。
        private const long MaxInflatedBytes = 64L * 1024 * 1024;
        private const int MaxObjects = 500000;
        private const int MaxFormDepth = 4;
        private const int MaxPages = 5000;
        private const long MaxTokens = 20000000; // 内容ストリームの字句の合計の上限

        private static readonly Encoding Latin1;
        private static readonly Encoding WinAnsi;
        private static readonly Encoding ShiftJis;
        private static readonly Encoding? EucJp;

        static PdfTextExtractor()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            Latin1 = Encoding.GetEncoding(28591);
            WinAnsi = Encoding.GetEncoding(1252);
            ShiftJis = Encoding.GetEncoding(932);
            try
            {
                EucJp = Encoding.GetEncoding(51932);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException)
            {
                EucJp = null; // EUC-JPを持たない環境では、そのフォントの文字は読まない
            }
        }

        /// <summary>先頭1024バイト以内に「%PDF-」があるか。拡張子だけPDFの別物を、壊れたPDFとして扱わないため。</summary>
        public static bool LooksLikePdf(byte[] head)
        {
            if (head == null) return false;
            var n = Math.Min(head.Length, 1024);
            for (var i = 0; i + 5 <= n; i++)
            {
                if (head[i] == (byte)'%' && head[i + 1] == (byte)'P' && head[i + 2] == (byte)'D' && head[i + 3] == (byte)'F' && head[i + 4] == (byte)'-') return true;
            }

            return false;
        }

        /// <summary>
        /// 文字を取り出す。PDFでない・暗号化されている場合は<see cref="OfficeTextResult.Unreadable"/>を返す。
        /// 構造を読めない場合は<see cref="InvalidDataException"/>を投げる。
        /// </summary>
        public static OfficeTextResult Extract(Stream source, int maxChars)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (maxChars < 1) throw new ArgumentOutOfRangeException(nameof(maxChars));
            byte[] bytes;
            using (var ms = new MemoryStream())
            {
                CopyBounded(source, ms, MaxFileBytes + 1);
                if (ms.Length > MaxFileBytes) throw new InvalidDataException("PDFが大きすぎます。");
                bytes = ms.ToArray();
            }

            if (!LooksLikePdf(bytes)) return new OfficeTextResult("", false, true);
            var doc = new Document(Latin1.GetString(bytes), maxChars);
            try
            {
                doc.Load();
                if (doc.Encrypted) return new OfficeTextResult("", false, true);
                doc.ReadPages();
            }
            catch (Exception ex) when (ex is FormatException || ex is OverflowException || ex is ArgumentException || ex is IndexOutOfRangeException || ex is KeyNotFoundException || ex is InvalidCastException)
            {
                // 壊れたPDFで想定外の形に当たっても、検索全体を止めず「読めないPDF」として扱う
                throw new InvalidDataException("PDFの構造を読めません。", ex);
            }

            return new OfficeTextResult(doc.Text, doc.Limited, false);
        }

        private static void CopyBounded(Stream source, Stream target, long limit)
        {
            var buffer = new byte[81920];
            long total = 0;
            int n;
            while (total < limit && (n = source.Read(buffer, 0, (int)Math.Min(buffer.Length, limit - total))) > 0)
            {
                target.Write(buffer, 0, n);
                total += n;
            }
        }

        // ---- PDFの値 ----

        private sealed class Name
        {
            public Name(string value) => Value = value;

            public string Value { get; }

            public override string ToString() => "/" + Value;
        }

        private sealed class Ref
        {
            public Ref(int number) => Number = number;

            public int Number { get; }
        }

        private sealed class PdfString
        {
            public PdfString(byte[] bytes) => Bytes = bytes;

            public byte[] Bytes { get; }
        }

        private sealed class Operator
        {
            public Operator(string value) => Value = value;

            public string Value { get; }
        }

        private sealed class Dict : Dictionary<string, object?>
        {
            public Dict()
                : base(StringComparer.Ordinal)
            {
            }
        }

        private sealed class PdfObject
        {
            public object? Value { get; set; }

            public int StreamStart { get; set; } = -1;

            public byte[]? Decoded { get; set; }
        }

        // ---- 字句解析（PDFファイルと内容ストリームの両方に使う。文字列は1文字=1バイトのLatin-1） ----

        private sealed class Lexer
        {
            private readonly string _s;
            private readonly bool _references;

            /// <param name="references">「番号 世代 R」を参照として読むか。内容ストリームには参照が無いので偽にして、数ごとの先読みを省く。</param>
            public Lexer(string s, int position = 0, bool references = true)
            {
                _s = s;
                Position = position;
                _references = references;
            }

            public int Position { get; set; }

            public bool AtEnd
            {
                get
                {
                    SkipSpace();
                    return Position >= _s.Length;
                }
            }

            private static bool IsSpace(char c) => c == ' ' || c == '\n' || c == '\r' || c == '\t' || c == '\f' || c == '\0';

            private static bool IsDelimiter(char c) => c == '(' || c == ')' || c == '<' || c == '>' || c == '[' || c == ']' || c == '{' || c == '}' || c == '/' || c == '%';

            public void SkipSpace()
            {
                while (Position < _s.Length)
                {
                    var c = _s[Position];
                    if (IsSpace(c))
                    {
                        Position++;
                    }
                    else if (c == '%')
                    {
                        while (Position < _s.Length && _s[Position] != '\n' && _s[Position] != '\r') Position++;
                    }
                    else
                    {
                        break;
                    }
                }
            }

            /// <summary>値を1つ読む。数値の後に「数 R」が続けば参照にする。配列・辞書の閉じ記号や演算子はOperatorで返す。</summary>
            public object? ReadObject(int depth = 0)
            {
                if (depth > 64) throw new InvalidDataException("PDFの入れ子が深すぎます。");
                SkipSpace();
                if (Position >= _s.Length) throw new InvalidDataException("PDFが途中で終わっています。");
                var c = _s[Position];
                switch (c)
                {
                    case '/':
                        return ReadName();
                    case '(':
                        return ReadLiteral();
                    case '[':
                        Position++;
                        var list = new List<object?>();
                        while (true)
                        {
                            SkipSpace();
                            if (Position >= _s.Length) throw new InvalidDataException("PDFの配列が閉じていません。");
                            if (_s[Position] == ']')
                            {
                                Position++;
                                return list;
                            }

                            list.Add(ReadObject(depth + 1));
                        }

                    case '<':
                        if (Position + 1 < _s.Length && _s[Position + 1] == '<')
                        {
                            Position += 2;
                            var dict = new Dict();
                            while (true)
                            {
                                SkipSpace();
                                if (Position + 1 >= _s.Length) throw new InvalidDataException("PDFの辞書が閉じていません。");
                                if (_s[Position] == '>' && _s[Position + 1] == '>')
                                {
                                    Position += 2;
                                    return dict;
                                }

                                if (!(ReadObject(depth + 1) is Name key)) throw new InvalidDataException("PDFの辞書のキーが名前ではありません。");
                                dict[key.Value] = ReadObject(depth + 1);
                            }
                        }

                        return ReadHex();
                    case ']':
                    case '>':
                    case ')':
                    case '{':
                    case '}':
                        Position++;
                        return new Operator(c.ToString());
                }

                var start = Position;
                while (Position < _s.Length && !IsSpace(_s[Position]) && !IsDelimiter(_s[Position])) Position++;
                var word = _s.Substring(start, Position - start);
                if (word.Length == 0)
                {
                    Position++;
                    return new Operator(c.ToString());
                }

                if (IsNumber(word))
                {
                    if (!double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return 0.0; // 「1.2.3」など。PDFの読み手の慣例に倣い0とする
                    if (_references && word.IndexOf('.') < 0 && TryReadReference(out _)) return new Ref((int)number);
                    return number;
                }

                switch (word)
                {
                    case "true": return true;
                    case "false": return false;
                    case "null": return null;
                }

                return new Operator(word);
            }

            // 「番号 世代 R」の形なら、位置を進めて真を返す。違えば位置を戻す。
            private bool TryReadReference(out int generation)
            {
                generation = 0;
                var save = Position;
                SkipSpace();
                var start = Position;
                while (Position < _s.Length && char.IsDigit(_s[Position])) Position++;
                if (Position > start && int.TryParse(_s.Substring(start, Position - start), NumberStyles.None, CultureInfo.InvariantCulture, out generation))
                {
                    SkipSpace();
                    if (Position < _s.Length && _s[Position] == 'R' && (Position + 1 >= _s.Length || IsSpace(_s[Position + 1]) || IsDelimiter(_s[Position + 1])))
                    {
                        Position++;
                        return true;
                    }
                }

                Position = save;
                return false;
            }

            private static bool IsNumber(string w)
            {
                var digits = false;
                for (var i = 0; i < w.Length; i++)
                {
                    var c = w[i];
                    if (char.IsDigit(c)) digits = true;
                    else if (!((c == '+' || c == '-') && i == 0) && c != '.') return false;
                }

                return digits;
            }

            private Name ReadName()
            {
                Position++;
                var sb = new StringBuilder();
                while (Position < _s.Length && !IsSpace(_s[Position]) && !IsDelimiter(_s[Position]))
                {
                    var c = _s[Position];
                    if (c == '#' && Position + 2 < _s.Length && IsHex(_s[Position + 1]) && IsHex(_s[Position + 2]))
                    {
                        sb.Append((char)Convert.ToByte(_s.Substring(Position + 1, 2), 16));
                        Position += 3;
                    }
                    else
                    {
                        sb.Append(c);
                        Position++;
                    }
                }

                return new Name(sb.ToString());
            }

            private static bool IsHex(char c) => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');

            private PdfString ReadHex()
            {
                Position++;
                var digits = new StringBuilder();
                while (Position < _s.Length && _s[Position] != '>')
                {
                    if (IsHex(_s[Position])) digits.Append(_s[Position]);
                    Position++;
                }

                Position++;
                if (digits.Length % 2 == 1) digits.Append('0');
                var bytes = new byte[digits.Length / 2];
                for (var i = 0; i < bytes.Length; i++) bytes[i] = Convert.ToByte(digits.ToString(i * 2, 2), 16);
                return new PdfString(bytes);
            }

            private PdfString ReadLiteral()
            {
                Position++;
                var bytes = new List<byte>();
                var nest = 1;
                while (Position < _s.Length)
                {
                    var c = _s[Position++];
                    if (c == '\\' && Position < _s.Length)
                    {
                        var e = _s[Position++];
                        switch (e)
                        {
                            case 'n': bytes.Add((byte)'\n'); break;
                            case 'r': bytes.Add((byte)'\r'); break;
                            case 't': bytes.Add((byte)'\t'); break;
                            case 'b': bytes.Add(8); break;
                            case 'f': bytes.Add(12); break;
                            case '\r':
                                if (Position < _s.Length && _s[Position] == '\n') Position++;
                                break;
                            case '\n':
                                break;
                            default:
                                if (e >= '0' && e <= '7')
                                {
                                    var value = e - '0';
                                    for (var k = 0; k < 2 && Position < _s.Length && _s[Position] >= '0' && _s[Position] <= '7'; k++) value = (value * 8) + (_s[Position++] - '0');
                                    bytes.Add((byte)value);
                                }
                                else
                                {
                                    bytes.Add((byte)e); // \( \) \\ と、未定義の\xはx
                                }

                                break;
                        }
                    }
                    else if (c == '(')
                    {
                        nest++;
                        bytes.Add((byte)c);
                    }
                    else if (c == ')')
                    {
                        if (--nest == 0) break;
                        bytes.Add((byte)c);
                    }
                    else
                    {
                        bytes.Add((byte)c);
                    }
                }

                return new PdfString(bytes.ToArray());
            }

            /// <summary>値を1つ読む。壊れていればnullを返す。</summary>
            public object? ReadObjectSafe()
            {
                try
                {
                    return ReadObject();
                }
                catch (InvalidDataException)
                {
                    return null;
                }
            }

            /// <summary>インライン画像（BI … ID データ EI）のデータ部分を飛ばす。</summary>
            public void SkipInlineImage()
            {
                if (Position < _s.Length && IsSpace(_s[Position])) Position++;
                while (Position + 2 <= _s.Length)
                {
                    if (_s[Position] == 'E' && _s[Position + 1] == 'I' && (Position == 0 || IsSpace(_s[Position - 1]))
                        && (Position + 2 == _s.Length || IsSpace(_s[Position + 2])))
                    {
                        Position += 2;
                        return;
                    }

                    Position++;
                }

                Position = _s.Length;
            }
        }

        // ---- 文書 ----

        private sealed class Document
        {
            private static readonly Regex Trailer = new Regex(@"trailer\s*<<", RegexOptions.CultureInvariant);

            private readonly string _s;
            private readonly int _maxChars;
            private readonly Dictionary<int, PdfObject> _objects = new Dictionary<int, PdfObject>();
            private readonly List<Dict> _trailers = new List<Dict>();
            private readonly StringBuilder _text = new StringBuilder();
            private long _inflated;
            private long _tokens;
            private double? _lastY;
            private double _formY;
            private readonly Dictionary<int, FontDecoder?> _fontsByObject = new Dictionary<int, FontDecoder?>();

            public Document(string s, int maxChars)
            {
                _s = s;
                _maxChars = maxChars;
            }

            public bool Encrypted { get; private set; }

            public bool Limited { get; private set; }

            private bool Full { get; set; }

            public string Text => _text.Length > _maxChars ? _text.ToString(0, _maxChars) : _text.ToString();

            public void Load()
            {
                var trailers = new List<(int Index, Dict Dict)>();
                var search = 0; // ストリームの中身は飛ばす。偶然現れた「n 0 obj」を拾わないように
                while (true)
                {
                    var at = _s.IndexOf("obj", search, StringComparison.Ordinal);
                    if (at < 0) break;
                    search = at + 3;
                    if (!TryObjectHeader(at, out var number, out var headerStart)) continue;
                    if (_objects.Count > MaxObjects) throw new InvalidDataException("PDFのオブジェクトが多すぎます。");
                    var lexer = new Lexer(_s, at + 3);
                    object? value;
                    try
                    {
                        value = lexer.ReadObject();
                    }
                    catch (InvalidDataException)
                    {
                        continue; // 1つ壊れていても、ほかのオブジェクトは読む
                    }

                    var obj = new PdfObject { Value = value };
                    var save = lexer.Position;
                    if (value is Dict && lexer.ReadObjectSafe() is Operator op && op.Value == "stream")
                    {
                        var p = lexer.Position;
                        if (p < _s.Length && _s[p] == '\r') p++;
                        if (p < _s.Length && _s[p] == '\n') p++;
                        obj.StreamStart = p;
                        // 長さが直接書かれていて正しければ、それで飛ばす（中身に「endstream」という文字列があっても誤らない）。
                        // 長さが後ろのオブジェクトへの参照なら、最初の「endstream」まで飛ばす。
                        var declared = Get((Dict)value!, "Length") is double l && l >= 0 && l <= _s.Length - p ? (int)l : -1;
                        var end = declared >= 0 && EndsAtEndstream(p + declared) ? p + declared : _s.IndexOf("endstream", p, StringComparison.Ordinal);
                        search = end < 0 ? _s.Length : end;
                    }
                    else
                    {
                        lexer.Position = save;
                    }

                    _objects[number] = obj; // 追記更新で同じ番号が再定義されたら、後のものを使う
                    if (value is Dict d && Is(d, "Type", "XRef")) trailers.Add((headerStart, d));
                }

                foreach (Match m in Trailer.Matches(_s))
                {
                    try
                    {
                        if (new Lexer(_s, m.Index + 7).ReadObject() is Dict d) trailers.Add((m.Index, d));
                    }
                    catch (InvalidDataException)
                    {
                    }
                }

                // 追記更新されたPDFでは、ファイルの後ろにある相互参照ほど新しい
                _trailers.AddRange(trailers.OrderBy(t => t.Index).Select(t => t.Dict));

                if (_objects.Count == 0) throw new InvalidDataException("PDFのオブジェクトが見つかりません。");
                Encrypted = _trailers.Any(t => t.ContainsKey("Encrypt"));
                if (Encrypted) return;

                // オブジェクトストリーム（PDF 1.5以降）の中のオブジェクトを読む。直接書かれたものを優先する。
                foreach (var pair in _objects.ToList())
                {
                    if (!(pair.Value.Value is Dict d) || !Is(d, "Type", "ObjStm")) continue;
                    var data = Stream(pair.Value);
                    if (data == null) continue;
                    var n = (int)Number(d, "N");
                    var first = Number(d, "First");
                    var content = Latin1.GetString(data);
                    var header = new Lexer(content);
                    for (var i = 0; i < n && i < 100000; i++)
                    {
                        if (!(header.ReadObjectSafe() is double num) || !(header.ReadObjectSafe() is double off)) break;
                        var at = first + off;
                        if (_objects.ContainsKey((int)num) || at < 0 || at >= content.Length) continue;
                        try
                        {
                            _objects[(int)num] = new PdfObject { Value = new Lexer(content, (int)at).ReadObject() };
                        }
                        catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentOutOfRangeException)
                        {
                        }
                    }
                }
            }

            // atの「obj」が「番号 世代 obj」の見出しなら真。前後の区切りも確かめる（endobjや名前の一部を拾わない）。
            private bool TryObjectHeader(int at, out int number, out int start)
            {
                number = 0;
                start = at;
                var after = at + 3;
                if (after < _s.Length && !IsPdfSpace(_s[after]) && !IsPdfDelimiter(_s[after])) return false;
                var p = at - 1;
                if (p < 0 || !IsPdfSpace(_s[p])) return false;
                while (p >= 0 && IsPdfSpace(_s[p])) p--;
                var genEnd = p;
                while (p >= 0 && _s[p] >= '0' && _s[p] <= '9') p--;
                if (genEnd - p < 1 || genEnd - p > 5) return false;
                if (p < 0 || !IsPdfSpace(_s[p])) return false;
                while (p >= 0 && IsPdfSpace(_s[p])) p--;
                var numEnd = p;
                while (p >= 0 && _s[p] >= '0' && _s[p] <= '9') p--;
                if (numEnd - p < 1 || numEnd - p > 10) return false;
                start = p + 1;
                return int.TryParse(_s.Substring(start, numEnd - p), NumberStyles.None, CultureInfo.InvariantCulture, out number);
            }

            private static bool IsPdfSpace(char c) => c == ' ' || c == '\n' || c == '\r' || c == '\t' || c == '\f' || c == '\0';

            private static bool IsPdfDelimiter(char c) => c == '(' || c == ')' || c == '<' || c == '>' || c == '[' || c == ']' || c == '{' || c == '}' || c == '/' || c == '%';

            public void ReadPages()
            {
                var pages = new List<(Dict Page, Dict? Resources)>();
                var root = _trailers.Select(t => Resolve(t.TryGetValue("Root", out var r) ? r : null) as Dict).LastOrDefault(r => r != null);
                if (root != null && Resolve(Get(root, "Pages")) is Dict tree) CollectPages(tree, null, pages, new HashSet<Dict>(), 0);
                if (pages.Count == 0)
                {
                    // ページの木を辿れない（壊れた相互参照など）ときは、番号順にページを拾う。
                    foreach (var o in _objects.OrderBy(p => p.Key))
                    {
                        if (o.Value.Value is Dict d && Is(d, "Type", "Page")) pages.Add((d, Resolve(Get(d, "Resources")) as Dict));
                    }
                }

                foreach (var page in pages.Take(MaxPages))
                {
                    if (Full) break;
                    var content = new MemoryStream();
                    // Contentsは、ストリームへの参照、参照の配列、または配列への参照。
                    var contents = Get(page.Page, "Contents");
                    if (contents is Ref cr && _objects.TryGetValue(cr.Number, out var co) && co.Value is List<object?> referenced) contents = referenced;
                    foreach (var part in AsList(contents))
                    {
                        var data = StreamOf(part);
                        if (data == null) continue;
                        content.Write(data, 0, data.Length);
                        content.WriteByte((byte)'\n');
                    }

                    Interpret(content.ToArray(), page.Resources, 0);
                    NewLine();
                    _lastY = null;
                }
            }

            private void CollectPages(Dict node, Dict? inherited, List<(Dict, Dict?)> pages, HashSet<Dict> seen, int depth)
            {
                if (depth > 64 || !seen.Add(node) || pages.Count >= MaxPages) return;
                var resources = Resolve(Get(node, "Resources")) as Dict ?? inherited;
                if (Is(node, "Type", "Page") || (!node.ContainsKey("Kids") && node.ContainsKey("Contents")))
                {
                    pages.Add((node, resources));
                    return;
                }

                foreach (var kid in AsList(Resolve(Get(node, "Kids"))))
                {
                    if (Resolve(kid) is Dict child) CollectPages(child, resources, pages, seen, depth + 1);
                }
            }

            // ---- 内容ストリームの解釈 ----

            private void Interpret(byte[] content, Dict? resources, int depth)
            {
                var lexer = new Lexer(Latin1.GetString(content), 0, false);
                var operands = new List<object?>();
                var fonts = new Dictionary<string, FontDecoder?>(StringComparer.Ordinal);
                FontDecoder? font = null;
                double lineY = 0; // 行の基準のy座標（拡大縮小・回転は考えない）
                double leading = 0;
                double baseY = _formY; // cmで動かした原点のy（拡大縮小は考えない）
                var saved = new Stack<double>();
                while (!Full && !lexer.AtEnd)
                {
                    if (++_tokens > MaxTokens)
                    {
                        // フォームの入れ子・繰り返しで処理が膨らむファイルは、ここで打ち切る
                        Limited = true;
                        Full = true;
                        break;
                    }

                    object? token;
                    try
                    {
                        token = lexer.ReadObject();
                    }
                    catch (InvalidDataException)
                    {
                        break; // 壊れた内容ストリームは、読めたところまで
                    }

                    if (!(token is Operator op))
                    {
                        if (operands.Count < 64) operands.Add(token);
                        continue;
                    }

                    switch (op.Value)
                    {
                        case "BT":
                            lineY = 0;
                            break;
                        case "q":
                            if (saved.Count < 64) saved.Push(baseY);
                            break;
                        case "Q":
                            if (saved.Count > 0) baseY = saved.Pop();
                            break;
                        case "cm":
                            if (operands.Count >= 6 && operands[5] is double cy) baseY += cy;
                            break;
                        case "Tf":
                            if (operands.Count >= 1 && operands[0] is Name fontName) font = Font(fontName.Value, resources, fonts);
                            break;
                        case "TL":
                            if (operands.Count >= 1 && operands[0] is double tl) leading = tl;
                            break;
                        case "Tj":
                            Show(operands.LastOrDefault(), font, baseY + lineY);
                            break;
                        case "'":
                        case "\"":
                            lineY -= leading;
                            NewLine();
                            Show(operands.LastOrDefault(), font, baseY + lineY);
                            break;
                        case "TJ":
                            if (operands.LastOrDefault() is List<object?> items)
                            {
                                foreach (var item in items)
                                {
                                    if (item is double gap)
                                    {
                                        // 字送りの大きな空き（1000分の1em単位）は、欧文の語の区切りとみなす
                                        if (gap < -250 && font != null && font.IsSimple && _lastY.HasValue) Append(" ");
                                    }
                                    else
                                    {
                                        Show(item, font, baseY + lineY);
                                    }
                                }
                            }

                            break;
                        case "Td":
                        case "TD":
                            if (operands.Count >= 2 && operands[1] is double ty)
                            {
                                lineY += ty;
                                if (op.Value == "TD") leading = -ty;
                            }

                            break;
                        case "Tm":
                            if (operands.Count >= 6 && operands[5] is double y) lineY = y;
                            break;
                        case "T*":
                            lineY -= leading;
                            NewLine();
                            break;
                        case "Do":
                            if (depth < MaxFormDepth && operands.Count >= 1 && operands[0] is Name xName)
                            {
                                var outer = _formY;
                                _formY = baseY;
                                Form(xName.Value, resources, depth);
                                _formY = outer;
                            }

                            break;
                        case "ID":
                            lexer.SkipInlineImage();
                            break;
                    }

                    operands.Clear();
                }
            }

            // 前に文字を置いた行と違う高さに文字を置くときだけ改行する。同じ行の文字が複数のBT…ETに分かれていても、語が途切れないように。
            private void Show(object? value, FontDecoder? font, double y)
            {
                if (!(value is PdfString s)) return;
                var text = NormalizeIdeographs(font?.Decode(s.Bytes) ?? WinAnsi.GetString(s.Bytes));
                if (text.Length == 0) return;
                if (_lastY.HasValue && Math.Abs(_lastY.Value - y) > 0.5) NewLine();
                _lastY = y;
                Append(text);
            }

            /// <summary>
            /// 康煕部首（U+2F00〜U+2FDF）とCJK互換漢字（U+F900〜U+FAFF）を、通常の漢字に直す。
            /// Wordなどが出力したPDFは対応表が「⾒」（康煕部首）を指すことがあり、そのままでは「見積」で検索できないため。
            /// 全角・半角などほかの文字は変えない（検索語の扱いを変えないため）。
            /// </summary>
            private static string NormalizeIdeographs(string text)
            {
                StringBuilder? sb = null;
                for (var i = 0; i < text.Length; i++)
                {
                    var c = text[i];
                    if ((c >= '\u2F00' && c <= '\u2FDF') || (c >= '\uF900' && c <= '\uFAFF'))
                    {
                        sb = sb ?? new StringBuilder(text, 0, i, text.Length);
                        sb.Append(c.ToString().Normalize(NormalizationForm.FormKC));
                    }
                    else
                    {
                        sb?.Append(c);
                    }
                }

                return sb?.ToString() ?? text;
            }

            private void NewLine()
            {
                if (_text.Length > 0 && _text[_text.Length - 1] != '\n') Append("\n");
            }

            private void Form(string name, Dict? resources, int depth)
            {
                if (!(Resolve(Get(resources, "XObject")) is Dict xobjects)) return;
                var reference = Get(xobjects, name);
                if (!(reference is Ref r) || !_objects.TryGetValue(r.Number, out var obj) || !(obj.Value is Dict d) || !Is(d, "Subtype", "Form")) return;
                var data = Stream(obj);
                if (data == null) return;
                Interpret(data, Resolve(Get(d, "Resources")) as Dict ?? resources, depth + 1);
            }

            private FontDecoder? Font(string name, Dict? resources, Dictionary<string, FontDecoder?> cache)
            {
                if (cache.TryGetValue(name, out var cached)) return cached;
                FontDecoder? decoder = null;
                var entry = Resolve(Get(resources, "Font")) is Dict fonts ? Get(fonts, name) : null;
                // 同じフォントは全ページで共有されることが多い。対応表の解析は文書で1回にする。
                if (entry is Ref fontRef && _fontsByObject.TryGetValue(fontRef.Number, out var shared))
                {
                    cache[name] = shared;
                    return shared;
                }

                if (Resolve(entry) is Dict font)
                {
                    var toUnicode = StreamOf(Get(font, "ToUnicode"));
                    var encoding = Resolve(Get(font, "Encoding"));
                    var type0 = Is(font, "Subtype", "Type0");
                    decoder = new FontDecoder(toUnicode == null ? null : CMap.Parse(Latin1.GetString(toUnicode)), type0, (encoding as Name)?.Value);
                }

                cache[name] = decoder;
                if (entry is Ref r) _fontsByObject[r.Number] = decoder;
                return decoder;
            }

            // ---- 文字の蓄積 ----

            private void Append(string value)
            {
                if (Full || string.IsNullOrEmpty(value)) return;
                _text.Append(value);
                if (_text.Length > _maxChars)
                {
                    Full = true;
                    Limited = true;
                }
            }

            // ---- オブジェクトとストリーム ----

            private object? Resolve(object? value)
            {
                for (var i = 0; i < 32 && value is Ref r; i++)
                {
                    value = _objects.TryGetValue(r.Number, out var o) ? o.Value : null;
                }

                return value is Ref ? null : value;
            }

            private static object? Get(Dict? dict, string key) => dict != null && dict.TryGetValue(key, out var v) ? v : null;

            private static bool Is(Dict dict, string key, string name) => Get(dict, key) is Name n && n.Value == name;

            private double Number(Dict dict, string key) => Resolve(Get(dict, key)) is double d ? d : 0;

            private static IEnumerable<object?> AsList(object? value) => value is List<object?> list ? list : value == null ? Enumerable.Empty<object?>() : new[] { value };

            private byte[]? StreamOf(object? value)
            {
                return value is Ref r && _objects.TryGetValue(r.Number, out var o) ? Stream(o) : null;
            }

            private byte[]? Stream(PdfObject obj)
            {
                if (obj.Decoded != null) return obj.Decoded;
                if (obj.StreamStart < 0 || !(obj.Value is Dict dict)) return null;
                var length = Resolve(Get(dict, "Length")) is double l ? (int)l : -1;
                var start = obj.StreamStart;
                if (length < 0 || start + length > _s.Length || !EndsAtEndstream(start + length))
                {
                    var end = _s.IndexOf("endstream", start, StringComparison.Ordinal);
                    if (end < 0) return null;
                    length = end - start;
                    while (length > 0 && (_s[start + length - 1] == '\n' || _s[start + length - 1] == '\r')) length--;
                }

                var raw = Latin1.GetBytes(_s.Substring(start, length));
                var filters = AsList(Resolve(Get(dict, "Filter"))).Select(f => (Resolve(f) as Name)?.Value).ToList();
                foreach (var filter in filters)
                {
                    switch (filter)
                    {
                        case "FlateDecode":
                        case "Fl":
                            raw = Inflate(raw);
                            break;
                        case "ASCIIHexDecode":
                        case "AHx":
                            raw = AsciiHex(raw);
                            break;
                        case "ASCII85Decode":
                        case "A85":
                            raw = Ascii85(raw);
                            break;
                        case "LZWDecode":
                        case "LZW":
                            raw = Lzw(raw, !(Resolve(Get(Resolve(Get(dict, "DecodeParms")) as Dict, "EarlyChange")) is double early) || early != 0);
                            break;
                        case "RunLengthDecode":
                        case "RL":
                            raw = RunLength(raw);
                            break;
                        default:
                            return null; // 画像の圧縮（DCT・JPX・CCITT・JBIG2）など、文字に関係しない形式は読まない
                    }

                    if (raw == null) return null;
                }

                obj.Decoded = raw;
                return raw;
            }

            private bool EndsAtEndstream(int p)
            {
                while (p < _s.Length && (_s[p] == '\r' || _s[p] == '\n' || _s[p] == ' ')) p++;
                return string.CompareOrdinal(_s, p, "endstream", 0, 9) == 0;
            }

            // 展開後の大きさを合計で数え、上限を超えたら打ち切る。超えたら偽を返す。
            private bool Count(long n)
            {
                _inflated += n;
                if (_inflated <= MaxInflatedBytes) return true;
                Limited = true;
                Full = true;
                return false;
            }

            private static byte[] AsciiHex(byte[] data)
            {
                var output = new List<byte>(data.Length / 2);
                var high = -1;
                foreach (var b in data)
                {
                    if (b == '>') break;
                    var v = b >= '0' && b <= '9' ? b - '0' : b >= 'a' && b <= 'f' ? b - 'a' + 10 : b >= 'A' && b <= 'F' ? b - 'A' + 10 : -1;
                    if (v < 0) continue; // 空白など
                    if (high < 0)
                    {
                        high = v;
                    }
                    else
                    {
                        output.Add((byte)((high << 4) | v));
                        high = -1;
                    }
                }

                if (high >= 0) output.Add((byte)(high << 4));
                return output.ToArray();
            }

            private byte[]? Ascii85(byte[] data)
            {
                var output = new MemoryStream();
                var group = new int[5];
                var n = 0;
                var i = 0;
                if (data.Length >= 2 && data[0] == '<' && data[1] == '~') i = 2;
                for (; i < data.Length; i++)
                {
                    var b = data[i];
                    if (b == '~') break;
                    if (b == 'z' && n == 0)
                    {
                        if (!Count(4)) return output.ToArray();
                        output.Write(new byte[4], 0, 4);
                        continue;
                    }

                    if (b < '!' || b > 'u') continue; // 空白など
                    group[n++] = b - '!';
                    if (n < 5) continue;
                    if (!Count(4)) return output.ToArray();
                    WriteGroup(output, group, 4);
                    n = 0;
                }

                if (n > 1)
                {
                    for (var k = n; k < 5; k++) group[k] = 84;
                    WriteGroup(output, group, n - 1);
                }

                return output.ToArray();
            }

            private static void WriteGroup(Stream output, int[] group, int bytes)
            {
                ulong value = 0;
                for (var k = 0; k < 5; k++) value = (value * 85) + (ulong)group[k];
                for (var k = 0; k < bytes; k++) output.WriteByte((byte)(value >> (24 - (8 * k))));
            }

            private byte[] Lzw(byte[] data, bool earlyChange)
            {
                var output = new MemoryStream();
                var table = new List<byte[]>(4096);
                void Reset()
                {
                    table.Clear();
                    for (var k = 0; k < 256; k++) table.Add(new[] { (byte)k });
                    table.Add(new byte[0]); // 256: 表の初期化
                    table.Add(new byte[0]); // 257: 終わり
                }

                Reset();
                var width = 9;
                byte[]? previous = null;
                long bits = 0;
                var bitCount = 0;
                foreach (var b in data)
                {
                    bits = (bits << 8) | b;
                    bitCount += 8;
                    while (bitCount >= width)
                    {
                        var code = (int)((bits >> (bitCount - width)) & ((1 << width) - 1));
                        bitCount -= width;
                        if (code == 256)
                        {
                            Reset();
                            width = 9;
                            previous = null;
                            continue;
                        }

                        if (code == 257) return output.ToArray();
                        byte[] entry;
                        if (code < table.Count) entry = table[code];
                        else if (code == table.Count && previous != null) entry = Concat(previous, previous[0]);
                        else return output.ToArray(); // 壊れたデータは読めたところまで

                        if (!Count(entry.Length)) return output.ToArray();
                        output.Write(entry, 0, entry.Length);
                        if (previous != null && table.Count < 4096) table.Add(Concat(previous, entry[0]));
                        previous = entry;
                        var next = table.Count + (earlyChange ? 1 : 0);
                        width = next >= 2048 ? 12 : next >= 1024 ? 11 : next >= 512 ? 10 : 9; // EarlyChange=1なら1つ早く幅を広げる
                    }
                }

                return output.ToArray();
            }

            private static byte[] Concat(byte[] head, byte last)
            {
                var result = new byte[head.Length + 1];
                Buffer.BlockCopy(head, 0, result, 0, head.Length);
                result[head.Length] = last;
                return result;
            }

            private byte[] RunLength(byte[] data)
            {
                var output = new MemoryStream();
                var i = 0;
                while (i < data.Length)
                {
                    int length = data[i++];
                    if (length == 128) break;
                    if (length < 128)
                    {
                        var count = Math.Min(length + 1, data.Length - i);
                        if (!Count(count)) break;
                        output.Write(data, i, count);
                        i += count;
                    }
                    else if (i < data.Length)
                    {
                        var count = 257 - length;
                        if (!Count(count)) break;
                        for (var k = 0; k < count; k++) output.WriteByte(data[i]);
                        i++;
                    }
                }

                return output.ToArray();
            }

            private byte[]? Inflate(byte[] data)
            {
                if (data.Length < 2) return new byte[0];
                var offset = (data[0] & 0x0F) == 8 && ((data[0] << 8) | data[1]) % 31 == 0 ? 2 : 0; // zlibの見出し
                using (var input = new MemoryStream(data, offset, data.Length - offset))
                using (var inflate = new DeflateStream(input, CompressionMode.Decompress))
                using (var output = new MemoryStream())
                {
                    var buffer = new byte[16384];
                    try
                    {
                        int n;
                        while ((n = inflate.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            if (!Count(n)) break;

                            output.Write(buffer, 0, n);
                        }
                    }
                    catch (InvalidDataException)
                    {
                        // 末尾の壊れた圧縮データは、読めたところまで使う（PDFでは珍しくない）
                    }

                    return output.ToArray();
                }
            }
        }

        // ---- 文字コード→Unicode ----

        private sealed class FontDecoder
        {
            private readonly CMap? _toUnicode;
            private readonly bool _type0;
            private readonly string? _encoding;

            public FontDecoder(CMap? toUnicode, bool type0, string? encoding)
            {
                _toUnicode = toUnicode;
                _type0 = type0;
                _encoding = encoding;
            }

            /// <summary>1バイトの欧文フォント（空白を推測で補ってよい）。</summary>
            public bool IsSimple => !_type0;

            public string Decode(byte[] bytes)
            {
                if (_toUnicode != null && _toUnicode.HasMappings) return _toUnicode.Decode(bytes, _type0 ? 2 : 1, _type0 ? null : WinAnsi);
                if (_type0)
                {
                    var e = _encoding ?? "";
                    if (e.IndexOf("RKSJ", StringComparison.Ordinal) >= 0) return ShiftJis.GetString(bytes);
                    if (e.StartsWith("EUC", StringComparison.Ordinal)) return EucJp?.GetString(bytes) ?? "";
                    if (e.StartsWith("UniJIS-UCS2", StringComparison.Ordinal) || e.StartsWith("UniJIS-UTF16", StringComparison.Ordinal)) return Encoding.BigEndianUnicode.GetString(bytes);
                    return ""; // 埋め込みCIDフォントで対応表が無い。文字を推測しない
                }

                return WinAnsi.GetString(bytes);
            }
        }

        private sealed class CMap
        {
            private static readonly Regex Hex = new Regex("<([0-9A-Fa-f\\s]*)>", RegexOptions.CultureInvariant);
            private readonly Dictionary<(int Length, uint Code), string> _map = new Dictionary<(int, uint), string>();
            private readonly List<(int Length, uint Low, uint High)> _spaces = new List<(int, uint, uint)>();
            private int[] _lengths = new int[0];

            public bool HasMappings => _map.Count > 0;

            public static CMap Parse(string text)
            {
                var cmap = new CMap();
                foreach (Match block in Regex.Matches(text, @"begincodespacerange(.*?)endcodespacerange", RegexOptions.Singleline))
                {
                    var hex = Hex.Matches(block.Groups[1].Value).Cast<Match>().Select(m => Clean(m.Groups[1].Value)).ToList();
                    for (var i = 0; i + 1 < hex.Count; i += 2)
                    {
                        if (hex[i].Length >= 2 && hex[i].Length <= 8) cmap._spaces.Add((hex[i].Length / 2, ToCode(hex[i]), ToCode(hex[i + 1])));
                    }
                }

                foreach (Match block in Regex.Matches(text, @"beginbfchar(.*?)endbfchar", RegexOptions.Singleline))
                {
                    var hex = Hex.Matches(block.Groups[1].Value).Cast<Match>().Select(m => Clean(m.Groups[1].Value)).ToList();
                    for (var i = 0; i + 1 < hex.Count; i += 2)
                    {
                        if (hex[i].Length >= 2 && hex[i].Length <= 8) cmap._map[(hex[i].Length / 2, ToCode(hex[i]))] = Utf16(hex[i + 1]);
                    }
                }

                foreach (Match block in Regex.Matches(text, @"beginbfrange(.*?)endbfrange", RegexOptions.Singleline))
                {
                    var body = block.Groups[1].Value;
                    var entry = new Regex(@"<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>\s*(<[0-9A-Fa-f\s]*>|\[[^\]]*\])", RegexOptions.CultureInvariant);
                    foreach (Match e in entry.Matches(body))
                    {
                        var lowHex = Clean(e.Groups[1].Value);
                        if (lowHex.Length < 2 || lowHex.Length > 8) continue;
                        var low = ToCode(lowHex);
                        var high = ToCode(Clean(e.Groups[2].Value));
                        if (high < low || high - low > 65535) continue;
                        var target = e.Groups[3].Value;
                        if (target.StartsWith("[", StringComparison.Ordinal))
                        {
                            var items = Hex.Matches(target).Cast<Match>().Select(m => Utf16(Clean(m.Groups[1].Value))).ToList();
                            for (uint c = low; c <= high && c - low < items.Count; c++) cmap._map[(lowHex.Length / 2, c)] = items[(int)(c - low)];
                        }
                        else
                        {
                            var start = Utf16(Clean(target.Trim('<', '>')));
                            if (start.Length == 0) continue;
                            for (uint c = low; c <= high; c++)
                            {
                                // 範囲内では最後の1文字（UTF-16の1単位）だけを増やす
                                var last = (char)(start[start.Length - 1] + (c - low));
                                cmap._map[(lowHex.Length / 2, c)] = start.Substring(0, start.Length - 1) + last;
                            }
                        }
                    }
                }

                cmap._lengths = cmap._spaces.Select(sp => sp.Length).Distinct().OrderBy(l => l).ToArray();
                return cmap;
            }

            /// <param name="fallback">対応表に無い1バイトの文字を読む文字コード（欧文フォントだけ。CIDフォントでは推測しない）。</param>
            public string Decode(byte[] bytes, int defaultLength, Encoding? fallback)
            {
                var sb = new StringBuilder();
                var i = 0;
                while (i < bytes.Length)
                {
                    var length = CodeLength(bytes, i, defaultLength);
                    uint code = 0;
                    for (var k = 0; k < length && i + k < bytes.Length; k++) code = (code << 8) | bytes[i + k];
                    if (_map.TryGetValue((length, code), out var s)) sb.Append(s);
                    else if (fallback != null && length == 1) sb.Append(fallback.GetString(bytes, i, 1));
                    i += length;
                }

                return sb.ToString();
            }

            private int CodeLength(byte[] bytes, int i, int defaultLength)
            {
                if (_spaces.Count == 0) return defaultLength;
                foreach (var length in _lengths)
                {
                    if (i + length > bytes.Length) continue;
                    uint code = 0;
                    for (var k = 0; k < length; k++) code = (code << 8) | bytes[i + k];
                    foreach (var space in _spaces)
                    {
                        if (space.Length == length && code >= space.Low && code <= space.High) return length;
                    }
                }

                return defaultLength;
            }

            private static string Clean(string hex) => Regex.Replace(hex, "\\s", "");

            private static uint ToCode(string hex) => hex.Length == 0 ? 0 : Convert.ToUInt32(hex.Length > 8 ? hex.Substring(0, 8) : hex, 16);

            private static string Utf16(string hex)
            {
                if (hex.Length % 4 != 0) hex = hex.PadRight(((hex.Length / 4) + 1) * 4, '0');
                var bytes = new byte[hex.Length / 2];
                for (var i = 0; i < bytes.Length; i++) bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
                return Encoding.BigEndianUnicode.GetString(bytes);
            }
        }
    }

}
