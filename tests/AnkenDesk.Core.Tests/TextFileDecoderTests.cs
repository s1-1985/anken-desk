using System;
using System.IO;
using System.Text;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>検索用のテキストの文字コード判別（BOM・UTF-8・Shift-JIS）。中身はすべてダミー。</summary>
    public sealed class TextFileDecoderTests
    {
        private static Encoding ShiftJis()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(932);
        }

        [Fact]
        public void Shift_jis_text_including_half_width_katakana_is_read()
        {
            const string text = "品番,品名,数量\r\nDUMMY-001,ﾀﾞﾐｰ部品,100\r\n～①髙";
            var result = TextFileDecoder.Decode(ShiftJis().GetBytes(text));

            Assert.Equal(TextFileEncoding.ShiftJis, result.Encoding);
            Assert.Equal(text, result.Text);
        }

        [Fact]
        public void Valid_utf8_is_preferred_over_shift_jis()
        {
            var result = TextFileDecoder.Decode(new UTF8Encoding(false).GetBytes("日本語とASCII"));

            Assert.Equal(TextFileEncoding.Utf8, result.Encoding);
            Assert.Equal("日本語とASCII", result.Text);
        }

        [Fact]
        public void Byte_order_marks_decide_the_encoding_and_are_not_part_of_the_text()
        {
            var utf8 = TextFileDecoder.Decode(new UTF8Encoding(true).GetPreamble().Plus(new UTF8Encoding(false).GetBytes("あ")));
            var le = TextFileDecoder.Decode(Encoding.Unicode.GetPreamble().Plus(Encoding.Unicode.GetBytes("い")));
            var be = TextFileDecoder.Decode(Encoding.BigEndianUnicode.GetPreamble().Plus(Encoding.BigEndianUnicode.GetBytes("う")));

            Assert.Equal((TextFileEncoding.Utf8Bom, "あ"), (utf8.Encoding, utf8.Text));
            Assert.Equal((TextFileEncoding.Utf16LeBom, "い"), (le.Encoding, le.Text));
            Assert.Equal((TextFileEncoding.Utf16BeBom, "う"), (be.Encoding, be.Text));
        }

        [Fact]
        public void Bytes_invalid_in_every_encoding_are_rejected_instead_of_replaced()
        {
            Assert.Throws<DecoderFallbackException>(() => TextFileDecoder.Decode(new byte[] { 0x81, 0xFF }));
            Assert.Throws<DecoderFallbackException>(() => TextFileDecoder.Decode(new byte[] { 0xEF, 0xBB, 0xBF, 0xC3 }));
        }

        [Fact]
        public void Empty_input_is_empty_utf8()
        {
            var result = TextFileDecoder.Decode(new byte[0]);

            Assert.Equal(TextFileEncoding.Utf8, result.Encoding);
            Assert.Equal("", result.Text);
        }

        [Fact]
        public void Files_over_the_size_limit_are_not_read()
        {
            using (var t = new TempDir())
            {
                var path = Path.Combine(t.Path, "big.txt");
                File.WriteAllBytes(path, new byte[11]);

                Assert.Throws<InvalidDataException>(() => TextFileDecoder.Read(path, 10));
            }
        }

        [Fact]
        public void Store_search_finds_words_in_shift_jis_csv_and_keeps_the_original()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Path.Combine(t.Path, "store"));
                var bytes = ShiftJis().GetBytes("調達先,回答\r\nダミー工業,見積辞退\r\n");
                var path = Path.Combine(t.Path, "回答一覧.csv");
                File.WriteAllBytes(path, bytes);
                var receipt = store.Receive(path, Guid.NewGuid(), DateTimeOffset.UtcNow);

                var result = store.SearchText("ダミー工業 辞退");

                Assert.Equal(receipt.Id, Assert.Single(result.Hits).ReceiptId);
                Assert.Contains("ダミー工業", result.Hits[0].Snippet);
                Assert.Empty(result.Errors);
                Assert.Equal(bytes, File.ReadAllBytes(path));
                Assert.Equal(bytes, File.ReadAllBytes(store.OriginalPath(receipt.Id)));
            }
        }
    }

    internal static class ByteArrayPlus
    {
        public static byte[] Plus(this byte[] first, byte[] second)
        {
            var result = new byte[first.Length + second.Length];
            Buffer.BlockCopy(first, 0, result, 0, first.Length);
            Buffer.BlockCopy(second, 0, result, first.Length, second.Length);
            return result;
        }
    }
}
