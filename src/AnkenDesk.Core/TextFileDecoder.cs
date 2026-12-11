using System;
using System.IO;
using System.Text;

namespace AnkenDesk.Core
{
    /// <summary>テキストを判別した文字コード。</summary>
    public enum TextFileEncoding
    {
        Utf8,
        Utf8Bom,
        Utf16LeBom,
        Utf16BeBom,
        ShiftJis,
    }

    /// <summary>判別した文字コードと、読んだ本文。</summary>
    public sealed class DecodedText
    {
        internal DecodedText(string text, TextFileEncoding encoding)
        {
            Text = text;
            Encoding = encoding;
        }

        public string Text { get; }

        public TextFileEncoding Encoding { get; }
    }

    /// <summary>
    /// 検索用に、テキストファイルの文字コードを判別して読む。
    /// BOM（UTF-8/UTF-16）→ BOMなしUTF-8 → Shift-JIS（Windowsの932、日本語版Windowsで作ったCSV・テキストに多い）の順に、
    /// 不正なバイトを許さずに試す。どれでも読めなければ<see cref="DecoderFallbackException"/>を投げる。推測で文字を置き換えない。
    /// </summary>
    public static class TextFileDecoder
    {
        private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);
        private static readonly Encoding StrictUtf16Le = new UnicodeEncoding(false, false, true);
        private static readonly Encoding StrictUtf16Be = new UnicodeEncoding(true, false, true);
        private static readonly Encoding StrictShiftJis;

        static TextFileDecoder()
        {
            // .NET Framework 4.8は932を標準で持つ。.NET（テストのnet8.0）は、提供元の登録が要る。二重に登録しても害はない。
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            StrictShiftJis = Encoding.GetEncoding(932, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        }

        /// <summary>バイト列を判別して読む。</summary>
        public static DecodedText Decode(byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            if (StartsWith(bytes, 0xEF, 0xBB, 0xBF)) return new DecodedText(StrictUtf8.GetString(bytes, 3, bytes.Length - 3), TextFileEncoding.Utf8Bom);
            if (StartsWith(bytes, 0xFF, 0xFE)) return new DecodedText(StrictUtf16Le.GetString(bytes, 2, bytes.Length - 2), TextFileEncoding.Utf16LeBom);
            if (StartsWith(bytes, 0xFE, 0xFF)) return new DecodedText(StrictUtf16Be.GetString(bytes, 2, bytes.Length - 2), TextFileEncoding.Utf16BeBom);

            try
            {
                return new DecodedText(StrictUtf8.GetString(bytes), TextFileEncoding.Utf8);
            }
            catch (DecoderFallbackException)
            {
                // UTF-8として不正なら、Shift-JISとして読めるかを試す。読めなければ、その例外をそのまま返す。
            }

            return new DecodedText(StrictShiftJis.GetString(bytes), TextFileEncoding.ShiftJis);
        }

        /// <summary>ファイルを判別して読む。<paramref name="maxBytes"/>を超えるファイルは読まない。</summary>
        public static DecodedText Read(string path, long maxBytes)
        {
            var info = new FileInfo(path);
            if (info.Length > maxBytes) throw new InvalidDataException("ファイルが大きすぎます。");
            return Decode(File.ReadAllBytes(path));
        }

        private static bool StartsWith(byte[] bytes, params byte[] prefix)
        {
            if (bytes.Length < prefix.Length) return false;
            for (var i = 0; i < prefix.Length; i++)
            {
                if (bytes[i] != prefix[i]) return false;
            }

            return true;
        }
    }
}
