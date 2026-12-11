using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>PDFのローカル本文抽出と、保管庫検索への接続。PDFはすべてテスト内で組み立てたダミー。</summary>
    public sealed class PdfTextExtractorTests
    {
        private static readonly Encoding Latin1 = Encoding.Latin1;

        /// <summary>ダミーPDFを組み立てる。相互参照表とtrailerも正しい位置で書く。</summary>
        private sealed class PdfBuilder
        {
            private readonly List<(int Number, string Body)> _objects = new List<(int, string)>();
            private string _trailerExtra = "";
            private bool _noTrailer;

            public PdfBuilder Obj(int number, string body)
            {
                _objects.Add((number, body));
                return this;
            }

            /// <summary>ストリームを持つオブジェクト。flateなら圧縮して/Filterを付ける。</summary>
            public PdfBuilder Stream(int number, string dict, byte[] data, bool flate = false)
            {
                if (flate) data = Zlib(data);
                var inner = dict.Trim();
                inner = inner.Substring(2, inner.Length - 4); // << >> を外す
                var head = "<<" + inner + " /Length " + data.Length + (flate ? " /Filter /FlateDecode" : "") + ">>\nstream\n";
                return Obj(number, head + Latin1.GetString(data) + "\nendstream");
            }

            public PdfBuilder Stream(int number, string dict, string data, bool flate = false) => Stream(number, dict, Latin1.GetBytes(data), flate);

            public PdfBuilder TrailerExtra(string extra)
            {
                _trailerExtra = extra;
                return this;
            }

            public PdfBuilder NoTrailer()
            {
                _noTrailer = true;
                return this;
            }

            public byte[] Build(string prefix = "")
            {
                var sb = new StringBuilder(prefix + "%PDF-1.7\n%âãÏÓ\n");
                var offsets = new SortedDictionary<int, int>();
                foreach (var o in _objects)
                {
                    offsets[o.Number] = sb.Length;
                    sb.Append(o.Number).Append(" 0 obj\n").Append(o.Body).Append("\nendobj\n");
                }

                if (!_noTrailer)
                {
                    var xref = sb.Length;
                    var size = offsets.Keys.DefaultIfEmpty(0).Max() + 1;
                    sb.Append("xref\n0 ").Append(size).Append("\n0000000000 65535 f \n");
                    for (var i = 1; i < size; i++) sb.Append((offsets.TryGetValue(i, out var at) ? at : 0).ToString("D10")).Append(offsets.ContainsKey(i) ? " 00000 n \n" : " 00000 f \n");
                    sb.Append("trailer\n<< /Size ").Append(size).Append(" /Root 1 0 R").Append(_trailerExtra).Append(" >>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
                }

                return Latin1.GetBytes(sb.ToString());
            }
        }

        private static byte[] Zlib(byte[] data)
        {
            using (var ms = new MemoryStream())
            {
                using (var z = new ZLibStream(ms, CompressionLevel.Optimal, true)) z.Write(data, 0, data.Length);
                return ms.ToArray();
            }
        }

        private const string Helvetica = "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>";

        /// <summary>1ページ・欧文フォントF1だけの文書。</summary>
        private static PdfBuilder OnePage(string content, bool flate = false, string font = Helvetica) => new PdfBuilder()
            .Obj(1, "<< /Type /Catalog /Pages 2 0 R >>")
            .Obj(2, "<< /Type /Pages /Kids [3 0 R] /Count 1 /Resources << /Font << /F1 5 0 R >> >> >>")
            .Obj(3, "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R >>")
            .Stream(4, "<< >>", content, flate)
            .Obj(5, font);

        /// <summary>CIDフォント（Identity-H）とToUnicodeの対応表。0001=試 0002=作 0003..0005=日,旦,旧（増分形式） 0010..0011=[程,表]（配列形式）</summary>
        private const string JapaneseCMap = "/CIDInit /ProcSet findresource begin 12 dict begin begincmap\n"
            + "/CMapName /Adobe-Identity-UCS def /CMapType 2 def\n"
            + "1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n"
            + "2 beginbfchar\n<0001> <8A66>\n<0002> <4F5C>\nendbfchar\n"
            + "2 beginbfrange\n<0003> <0005> <65E5>\n<0010> <0011> [<7A0B> <8868>]\nendbfrange\n"
            + "endcmap CMapName currentdict /CMap defineresource pop end end";

        private static PdfBuilder JapanesePage(string content) => new PdfBuilder()
            .Obj(1, "<< /Type /Catalog /Pages 2 0 R >>")
            .Obj(2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>")
            .Obj(3, "<< /Type /Page /Parent 2 0 R /Resources << /Font << /F2 5 0 R >> >> /Contents 4 0 R >>")
            .Stream(4, "<< >>", content, flate: true)
            .Obj(5, "<< /Type /Font /Subtype /Type0 /BaseFont /DUMMYGothic /Encoding /Identity-H /DescendantFonts [6 0 R] /ToUnicode 7 0 R >>")
            .Obj(6, "<< /Type /Font /Subtype /CIDFontType2 /BaseFont /DUMMYGothic /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> >>")
            .Stream(7, "<< >>", JapaneseCMap, flate: true);

        private static OfficeTextResult Extract(byte[] pdf, int maxChars = 131072)
        {
            using (var ms = new MemoryStream(pdf)) return PdfTextExtractor.Extract(ms, maxChars);
        }

        [Fact]
        public void Simple_font_text_with_escapes_and_line_breaks_is_extracted()
        {
            var pdf = OnePage("BT /F1 12 Tf 72 720 Td (Hello DUMMY-PART) Tj 0 -14 Td (Second \\(line\\) \\101\\102C caf\\351) Tj ET").Build();

            var result = Extract(pdf);

            Assert.False(result.Unreadable);
            Assert.False(result.Limited);
            Assert.Equal("Hello DUMMY-PART\nSecond (line) ABC café", result.Text.Trim());
        }

        [Fact]
        public void Japanese_cid_font_is_read_through_tounicode_bfchar_and_both_bfrange_forms()
        {
            var pdf = JapanesePage("BT /F2 10 Tf 100 700 Td <00010002> Tj [<0003> -300 <0004>] TJ <0005> Tj 0 -12 Td [<0010> 120 <0011>] TJ ET").Build();

            var text = Extract(pdf).Text;

            // CIDフォントでは字送りの空きを空白にしない（日本語の語を切らない）
            Assert.Equal("試作日旦旧\n程表", text.Trim());
        }

        [Fact]
        public void Kangxi_radicals_and_compatibility_ideographs_become_unified_ideographs_but_widths_are_kept()
        {
            // 0001=⾒（康煕部首 U+2F92） 0002=積 0003=隆（互換漢字 U+F9DC） 0004=Ａ（全角） 0005=ｶ（半角）
            var cmap = "1 begincodespacerange <0000> <FFFF> endcodespacerange 5 beginbfchar <0001> <2F92> <0002> <7A4D> <0003> <F9DC> <0004> <FF21> <0005> <FF76> endbfchar";
            var pdf = new PdfBuilder()
                .Obj(1, "<< /Type /Catalog /Pages 2 0 R >>")
                .Obj(2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>")
                .Obj(3, "<< /Type /Page /Parent 2 0 R /Resources << /Font << /F2 5 0 R >> >> /Contents 4 0 R >>")
                .Stream(4, "<< >>", "BT /F2 10 Tf 10 10 Td <00010002000300040005> Tj ET")
                .Obj(5, "<< /Type /Font /Subtype /Type0 /Encoding /Identity-H /DescendantFonts [] /ToUnicode 6 0 R >>")
                .Stream(6, "<< >>", cmap)
                .Build();

            Assert.Equal("見積隆Ａｶ", Extract(pdf).Text.Trim());
        }

        [Fact]
        public void Text_on_the_same_line_split_into_several_blocks_is_joined_and_other_lines_are_separated()
        {
            var pdf = OnePage("BT /F1 9 Tf 72 700 Td (DUM) Tj ET BT /F1 9 Tf 1 0 0 1 90 700 Tm (MY-) Tj ET BT 1 0 0 1 120 700 Tm (01) Tj ET "
                + "q 1 0 0 1 0 -20 cm BT 72 700 Td (NEXT) Tj ET Q BT 72 700 Td (SAME) Tj ET").Build();

            var text = Extract(pdf).Text;

            Assert.Contains("DUMMY-01", text);
            Assert.Contains("DUMMY-01\nNEXT\nSAME", text); // cmで下げた行は別の行、Qで戻った後は元の高さ
        }

        [Fact]
        public void Wide_gaps_in_tj_become_spaces_only_for_simple_fonts()
        {
            var pdf = OnePage("BT /F1 10 Tf 72 700 Td [(DUMMY) -600 (SPEC) -20 (A)] TJ ET").Build();

            Assert.Equal("DUMMY SPECA", Extract(pdf).Text.Trim());
        }

        /// <summary>pypdfのLZW符号化器で作った内容ストリーム（「LZWTEXT」、「row 0000 DUMMY」〜「row 0399 DUMMY」、「LZWEND」の順。符号長は9〜12ビットまで変わる）。pdfminerの復号器でも元に戻ることを確認済み。</summary>
        private const string LzwContentBase64 = ""
            + "gBCKggF5GGIgGIwEBUM0IhQ3GEKKhkEAoJhaK5UIpYKgphZqEBFKgKgUEgwgHELhsJEA2iMLigoORvO4giMvIhVJpNLMeKkgkUkg"
            + "cFg8phkOEA1HI5mEVmc1m8HnM7nsfkMjktElEqpFKo0xp82iIyEFTnk+oFYocno0rhVKG9NmU0sQwGdlnVnq1BrNsrkspQ2uVhm4"
            + "0vFUtFXoUmot/t45GuDuk3yNmqs/xV9xtHwA5w0Tp2TiOCy2JvlrzdupI5u+gudQiNx0t7tWMrecx9k12EiMp2eY0+2ttdHMH3ei"
            + "GFM39pxda4ediVg0Us5eZ1G31Q1HFM4+wGNSvOX5ma7FdHFf0PesnV4POx1JHFx7tiGN39m1924+GC+cRGLDPu5q/P07TIv6GAYs"
            + "q8LTPxAbshwz7pO80kFtpATUvM1sJPo2UKuBBsMMAHDdQ2/zfQ88bruet4cONEsEOVFDrOE97tOi9KxBkhUAvJFakhu7kXhk8DEQ"
            + "tHsahu9DXxy9cZPbByuhu+UhPtJ0QPKwAbv5IUAStC8sLeG8DSFBUiw/L8fBqG8IxwscKTNFMaQIG8NTaGAZQ7OEZvy7IbxJOwZR"
            + "PPUnxDMMXUBGNByvNKIMk2AZx3L0jwIG0gzsGciL1M9JuyG0lN4Gcm0VNEahtKdLyrUdOK6G0t0vLtVRVUsx0vMtNTjPlWTZJaIh"
            + "nN9bz3KDABtOteLtPNgUJMCkhtP9jBnQVk0XUtD2fRNpVJSkb2MGlI1jOTsqVRyxBpTLxWDQqku1caIhpUVsVWwE1XYGAaVTeFZQ"
            + "IGtXW5WF8XAroa1pblbXPZU0hrXbeBpX+DWnfVi4XZGHWzcNnYXaOKXit4a2rhdr41fNw223ga29f9csAGlLWNjrD5RYS3hpT7RB"
            + "rd+Q4BlVT5be+cZTmV+ZLf2fZipIaYHkuCwZiquhphWa4bpeN6NiOa4nqWRabi+a4zrGc5lj2a5Br2f6NkjRJdl+iXSGoZ5Y3gbX"
            + "Nsmi7bmjYWbtW57YGed7hnu9WXtug7RofATSGekbRpUjaywAZ6fu+o8Zr6khnqu76vyey7bre767zW6UxelK7z0G97O2FGx5xq3h"
            + "lt7RBvuXTcDQN6T90tN9YpM8dtv/ZzSGXB9TwvfxqGXE9Txfc8pm3ILFLXcVxugZcv5/M+XzYZc75/P+x6ew9TsfiwJHV6Bxk+18"
            + "CGPXthFvo3R9W7LFEf34PGoY760Qcd9722Bi8J+bxH+vqeQ/N5T0n/PON65KAaaT6vmevAh9T2zevdglA58D83xQNfu6gsQOX0OG"
            + "RqclehxX6sPOyDB+REQcs3hEgQGD+TYGshO0wwAMIAQsgFBeEcBYWQHfgmlesJYGQ8hg9WFkEYgwjgocmC0S4YQZhZBuI0KYPIIJ"
            + "wpJ3TK32E2IS7KDh+mVwrITC58ZqmVwyi8XaGrU2Vw5ITDuKEaDILsITEB+0YjPR2hxG2LcND+kJiVHmOkFCExPkIUhlcUiExUjn"
            + "IqEEdjqRacozOLqCDvx+kqeeSUZowxoPjJJ/kVZFA4jgf+TTZWZw+O/HiFEpYFHfiLI8ljM4kHfkHK+Wr9JAgxkRLohTM5GPrlS0"
            + "VmcVwYvldXJVIEdkhzFXSDRJMzpPSklqlKZ0o5aTBehIEGUcpEzXlY8eaCy5pSxeDOVH00pbu8mXKp283pfw2m5Ix106j3zSmQpC"
            + "fEYnSSBdFO+Yyno7Khn7GhU1BZtThmCq2gs4JgAgYZKxxFB5FA2lir6i0tViUFlzPSiTeKATzjc3GgsjqGUhmQt2jcwVxSBXLS2i"
            + "S66YTVm3TONSCF7UyaPHBp1PGBR2aPUCWLDKgS3mlUCQzM6gSMZXUCZDJqeVPkCy6gU0amVVptSlp1OUE0Loi06ODCapysqDVec1"
            + "P6qyzq5TuqtH43LujsuutE66Y1VpRWGlkgW011ny26O1Jq/RiWhYGrdYW+WBrBSBe0cKMU8orXyV1jHH2BrZYiW9CbBxooNXykkW"
            + "3RV8rzZSZDqpKSqnvIF2NPHa2qsPYx3lqrFxunTaqiFsJWJitZLF6Fm5FPUjtNi30tXtXBs/JWZ9qrR20mQ+enkxJAvuuHMGX0dn"
            + "6XTok/i61s4tv/utbeNyCbrWTvDLGU1z5byhuwuWQ0nL1yZujcu7syJI3rhJIGE19oyQtp5DGO0NL7Rwj3faVkdb7SxBzZexkbL8"
            + "Vwi2ne/9x5VIIv/fKSpLz+o6hDGcpDbpLo6jBNYhTboVo6te1Nt1OUdXcco26HKOrwO6bdD5HV5MZR7wzH27DbokI6wdi2/mOcJN"
            + "FbdFJHWFmytuiukPDcn8OnbXYkPENN1oYlmTTJaGKoH47vPhmVGXMaXiy5ApIeCsUP7yjdrLkFEh5DXStDI0xMuZLmVafIkzcMzP"
            + "x3NPPOJ8ZTYzzizJM3USvaxji23WecbaIzJOnPePZ3Z2zfPHQrtc95GnvnvJc/Mdz/0LQHSSy1fYloNp3FTlssUOwzZXTuNKK6dz"
            + "JRrTuPbE6dzZYXTuRrAadyXSzHdL9C0x1/iWuWv8VU71/i+n+v8aVD1/mSo2v8e1J1/mypmv8jVP1/kuqWO6qaFqtqFHzj8Ss2yx"
            + "UnDLbdz4vrJt7GlZ9xHvcfmRfe58erz29myum8T9OPyMuLb2S6+78NU5bD9guCYdsLhlvGO7E8M0FkSjXDND5JsjoUG2i+LZkodw"
            + "7HtmuEksctmygnDsjOk4dku0y38k2p0LavHdreX5+xbbHl/Ec3215fxXIk5MM265jmS3vIcR3A5/j/lubJp8xyNM3mOS7nY7uhoW"
            + "6XRAQKYxLdfqymMVZo6li9CGWLxYZBxxrIkqOyZmxlA/snSOz5svd1u+HVMkdnyXfXrd99C357ziW/mO7/YZwB3nF+A+840wN3nM"
            + "mCcsYM7327N+EPBZu1FhTwXdfIxXUhk3EQIHXSXUhlOlLroVqQ5o2V11OVIc4WW66HKkOeLpddD5SHZvZY4RKpDtTlHXRIUh5D1u"
            + "Qfcwqpk66KSkPMfB81JPljRVA+gkzdhQPpcr/SlCf1THrEfKB9fl/qygfaZi+/2H7F3vre+zV+OCnWPivu/L8n7dzvsZ1+b7LPHu"
            + "c9ffz5/j0/ztAP8PtD3k8PXpvvitEv8PbPWk1l2FQvdvUE6QGNIv6wFP1tLP9PjtMv9PNNOPvtPE2nLPRKIngvStSwOvVNUPpNVP"
            + "ctWQOvaNXwOoFHLQHPnKOvsNawOv1tcQOvjtdwOvNNfPvtgQPthQgvStiwgvVNkQgvXtlwgvaNnQgwYtowgvfNqQgv1trwgvjttQ"
            + "gvNNuvvtvwPtwwJvtqsvctzPpN0QzwAj9JvvXt2wwPaN4QyQBK1QzwZvZK3QzvgQyv1t9w6Q2q7wzv4Q6vNOBxADVHqPQOERECkH"
            + "qPSuGvvuHvcqOvpOJxKPYvWuLwPuMvirKvsOOxJPfOQRGiWHqP1uSxJPjuURJPNOVmYPZOXQPuYPvuZRZv+xYvVQIPpOdRZxMvtu"
            + "fPcugRawYuhxSiFHtPfLhRav1ulxavjunRavNOovvupwPuqxjvPLqvsOtRskhvVOvRqvXuwvpOxvcuyviu0Rzw8PWu2Rzw+QBMrx"
            + "uPKPtu5xrxCQ2iWPsO8RvO9QPu+R+vSu/vvvAvcvBx+vXvDR+vaPEx+wYvGPpPHR/x4Q2vJSDR6QBPLSDPkx9DVCEltiLgrgignA"
            + "iGliAg==";

        private static byte[] FilteredPage(string filter, byte[] encoded, string parms = "")
        {
            var pdf = Latin1.GetString(OnePage("").Build());
            var replaced = "4 0 obj\n<< /Length " + encoded.Length + " /Filter " + filter + parms + " >>\nstream\n" + Latin1.GetString(encoded) + "\nendstream";
            var start = pdf.IndexOf("4 0 obj", StringComparison.Ordinal);
            var end = pdf.IndexOf("endstream", start, StringComparison.Ordinal) + "endstream".Length;
            return Latin1.GetBytes(pdf.Substring(0, start) + replaced + pdf.Substring(end));
        }

        [Fact]
        public void Lzw_content_stream_is_decoded_across_code_width_changes()
        {
            var lines = Extract(FilteredPage("/LZWDecode", Convert.FromBase64String(LzwContentBase64))).Text.Trim().Split('\n');

            var expected = new[] { "LZWTEXT" }.Concat(Enumerable.Range(0, 400).Select(i => "row " + i.ToString("D4") + " DUMMY")).Concat(new[] { "LZWEND" });
            Assert.Equal(expected, lines);
        }

        [Fact]
        public void Ascii85_with_z_and_partial_group_and_ascii_hex_and_run_length_are_decoded()
        {
            // Pythonのbase64.a85encode(adobe=True)で作った値。4バイトのゼロは「z」になる。
            var a85 = Encoding.ASCII.GetBytes("<~6<#'\\7PQ#?0Ha>,+>GPm0ea_LA0<9d3&OZ(=B$^l<,*OE<!iU*!!#>b+>GPm0Ha>*+=L2T8PCQU<,*OE;u~>");
            Assert.Equal("A85TEXT\nTAIL", Extract(FilteredPage("/ASCII85Decode", a85)).Text.Trim());

            // ASCII85で包んだFlate（フィルタの連結）
            var flate = Zlib(Encoding.ASCII.GetBytes("BT 10 10 Td (CHAINED) Tj ET"));
            Assert.Equal("CHAINED", Extract(FilteredPage("[/ASCIIHexDecode /FlateDecode]", Encoding.ASCII.GetBytes(Convert.ToHexString(flate).ToLowerInvariant() + " >"))).Text.Trim());

            // RunLength：3バイトの文字そのまま＋「X」の4回繰り返し＋残り
            var run = new List<byte> { 2 };
            run.AddRange(Encoding.ASCII.GetBytes("BT "));
            run.AddRange(new byte[] { 0, (byte)'(' });
            run.AddRange(new byte[] { 257 - 4, (byte)'X' });
            var rest = Encoding.ASCII.GetBytes(") Tj ET");
            run.Add((byte)(rest.Length - 1));
            run.AddRange(rest);
            run.Add(128);
            Assert.Equal("XXXX", Extract(FilteredPage("/RunLengthDecode", run.ToArray())).Text.Trim());
        }

        [Fact]
        public void Image_only_filters_are_not_decoded()
        {
            var result = Extract(FilteredPage("/DCTDecode", Encoding.ASCII.GetBytes("BT (JPEGDATA) Tj ET")));

            Assert.Equal("", result.Text.Trim());
            Assert.False(result.Unreadable);
        }

        [Fact]
        public void Pages_follow_the_page_tree_order_and_inherited_resources_even_inside_object_streams()
        {
            // ページの木と各ページは圧縮されたオブジェクトストリームの中。Kidsの順はオブジェクト番号の逆。
            var objects = new[]
            {
                (2, "<< /Type /Pages /Kids [7 0 R 6 0 R] /Count 2 /Resources << /Font << /F1 5 0 R >> >> >>"),
                (6, "<< /Type /Page /Parent 2 0 R /Contents 9 0 R >>"),
                (7, "<< /Type /Page /Parent 2 0 R /Contents [8 0 R] >>"),
            };
            var header = new StringBuilder();
            var body = new StringBuilder();
            foreach (var (number, source) in objects)
            {
                header.Append(number).Append(' ').Append(body.Length).Append(' ');
                body.Append(source).Append('\n');
            }

            header.Append("99 -50 "); // 壊れた位置の項目。ほかのオブジェクトの読み取りを妨げないこと
            var stm = header + body.ToString();
            var pdf = new PdfBuilder()
                .Obj(1, "<< /Type /Catalog /Pages 2 0 R >>")
                .Stream(4, "<< /Type /ObjStm /N 4 /First " + header.Length + " >>", stm, flate: true)
                .Obj(5, Helvetica)
                .Stream(8, "<< >>", "BT /F1 9 Tf 10 10 Td (PAGEONE) Tj ET", flate: true)
                .Stream(9, "<< >>", "BT /F1 9 Tf 10 10 Td (PAGETWO) Tj ET", flate: true)
                .Stream(10, "<< /Type /XRef /Size 11 /Root 1 0 R /W [1 2 1] >>", new byte[] { 0 }) // 相互参照ストリーム形式の文書（中身は読まない）
                .NoTrailer()
                .Build();

            var text = Extract(pdf).Text;

            Assert.Equal("PAGEONE\nPAGETWO", text.Trim());
        }

        [Fact]
        public void Form_xobject_text_is_included_and_inline_image_bytes_are_skipped()
        {
            var image = "BI /W 4 /H 1 /BPC 8 /CS /G ID " + "ÿ(\u0000Tj xEI\u0080" + " EI ";
            var pdf = new PdfBuilder()
                .Obj(1, "<< /Type /Catalog /Pages 2 0 R >>")
                .Obj(2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>")
                .Obj(3, "<< /Type /Page /Parent 2 0 R /Resources << /Font << /F1 5 0 R >> /XObject << /Fm1 6 0 R >> >> /Contents 4 0 R >>")
                .Stream(4, "<< >>", "q " + image + "Q BT /F1 9 Tf 10 700 Td (BEFORE) Tj ET q 1 0 0 1 0 -100 cm /Fm1 Do Q BT /F1 9 Tf 10 500 Td (AFTER) Tj ET")
                .Obj(5, Helvetica)
                .Stream(6, "<< /Type /XObject /Subtype /Form /BBox [0 0 100 100] >>", "BT /F1 9 Tf 10 50 Td (FORMTEXT) Tj ET", flate: true)
                .Build();

            Assert.Equal("BEFORE\nFORMTEXT\nAFTER", Extract(pdf).Text.Trim());
        }

        [Fact]
        public void Shift_jis_cmap_without_tounicode_is_decoded()
        {
            var sjis = CodePagesEncoding(932).GetBytes("見積ダミー");
            var content = Latin1.GetBytes("BT /F3 10 Tf 10 10 Td <" + string.Concat(sjis.Select(b => b.ToString("X2"))) + "> Tj ET");
            var pdf = new PdfBuilder()
                .Obj(1, "<< /Type /Catalog /Pages 2 0 R >>")
                .Obj(2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>")
                .Obj(3, "<< /Type /Page /Parent 2 0 R /Resources << /Font << /F3 5 0 R >> >> /Contents 4 0 R >>")
                .Stream(4, "<< >>", content)
                .Obj(5, "<< /Type /Font /Subtype /Type0 /BaseFont /DUMMYMincho /Encoding /90ms-RKSJ-H /DescendantFonts [] >>")
                .Build();

            Assert.Equal("見積ダミー", Extract(pdf).Text.Trim());
        }

        [Fact]
        public void Cid_font_without_any_mapping_yields_no_guessed_text()
        {
            var pdf = new PdfBuilder()
                .Obj(1, "<< /Type /Catalog /Pages 2 0 R >>")
                .Obj(2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>")
                .Obj(3, "<< /Type /Page /Parent 2 0 R /Resources << /Font << /F2 5 0 R >> >> /Contents 4 0 R >>")
                .Stream(4, "<< >>", "BT /F2 10 Tf 10 10 Td <00410042> Tj ET")
                .Obj(5, "<< /Type /Font /Subtype /Type0 /Encoding /Identity-H /DescendantFonts [] >>")
                .Build();

            var result = Extract(pdf);

            Assert.Equal("", result.Text.Trim());
            Assert.False(result.Unreadable);
        }

        [Fact]
        public void Simple_font_with_partial_tounicode_falls_back_to_winansi_for_unmapped_codes()
        {
            var cmap = "1 begincodespacerange <00> <FF> endcodespacerange 1 beginbfchar <41> <2460> endbfchar";
            var pdf = OnePage("BT /F1 10 Tf 10 10 Td (ABC) Tj ET", font: "<< /Type /Font /Subtype /TrueType /ToUnicode 6 0 R >>")
                .Stream(6, "<< >>", cmap)
                .Build();

            Assert.Equal("①BC", Extract(pdf).Text.Trim());
        }

        [Fact]
        public void Later_incremental_update_wins_and_object_headers_inside_streams_are_ignored()
        {
            // 4番のストリームの中に「5 0 obj」という文字列がある。これをフォントの再定義と取り違えると文字が読めなくなる。
            var pdf = new PdfBuilder()
                .Obj(1, "<< /Type /Catalog /Pages 2 0 R >>")
                .Obj(2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>")
                .Obj(3, "<< /Type /Page /Parent 2 0 R /Resources << /Font << /F1 5 0 R >> >> /Contents 6 0 R >>")
                .Obj(5, Helvetica)
                .Stream(4, "<< >>", "% 5 0 obj << /Type /Font /Subtype /Type0 >> endobj\n")
                .Stream(6, "<< >>", "BT /F1 10 Tf 10 10 Td (OLDTEXT) Tj ET")
                .Stream(6, "<< >>", "BT /F1 10 Tf 10 10 Td (NEWTEXT) Tj ET") // 追記更新で6番を差し替えた
                .Build();

            Assert.Equal("NEWTEXT", Extract(pdf).Text.Trim());
        }

        [Fact]
        public void Newest_root_is_used_when_a_classic_file_is_updated_with_an_xref_stream()
        {
            var original = Latin1.GetString(OnePage("BT /F1 10 Tf 10 10 Td (OLDROOT) Tj ET").Build());
            var update = "11 0 obj\n<< /Type /Catalog /Pages 12 0 R >>\nendobj\n"
                + "12 0 obj\n<< /Type /Pages /Kids [13 0 R] /Count 1 /Resources << /Font << /F1 5 0 R >> >> >>\nendobj\n"
                + "13 0 obj\n<< /Type /Page /Parent 12 0 R /Contents 14 0 R >>\nendobj\n"
                + "14 0 obj\n<< /Length 37 >>\nstream\nBT /F1 10 Tf 10 10 Td (NEWROOT) Tj ET\nendstream\nendobj\n"
                + "20 0 obj\n<< /Type /XRef /Size 21 /Root 11 0 R /Prev 0 /W [1 2 1] /Length 1 >>\nstream\n\0\nendstream\nendobj\nstartxref\n0\n%%EOF\n";

            Assert.Equal("NEWROOT", Extract(Latin1.GetBytes(original + update)).Text.Trim());
        }

        [Fact]
        public void Encrypted_and_non_pdf_content_are_unreadable_not_errors()
        {
            var encrypted = OnePage("BT /F1 10 Tf (SECRET) Tj ET").Obj(9, "<< /Filter /Standard /V 2 /R 3 >>").TrailerExtra(" /Encrypt 9 0 R").Build();
            var locked = Extract(encrypted);
            Assert.True(locked.Unreadable);
            Assert.Equal("", locked.Text);

            var notPdf = Extract(Encoding.ASCII.GetBytes("hiddenneedle"));
            Assert.True(notPdf.Unreadable);
            Assert.Equal("", notPdf.Text);
        }

        [Fact]
        public void Header_after_leading_junk_is_accepted()
        {
            var pdf = OnePage("BT /F1 10 Tf 10 10 Td (JUNKOK) Tj ET").Build(prefix: new string('x', 200) + "\n");

            Assert.True(PdfTextExtractor.LooksLikePdf(pdf));
            Assert.Equal("JUNKOK", Extract(pdf).Text.Trim());
        }

        [Fact]
        public void Pdf_without_objects_is_an_error()
        {
            Assert.Throws<InvalidDataException>(() => Extract(Encoding.ASCII.GetBytes("%PDF-1.4\nnothing here\n%%EOF")));
        }

        [Theory]
        [InlineData("BT /F1 10 Tf 1.2.3 4 Td (ODDNUMBER) Tj ET", "ODDNUMBER")]
        [InlineData("BT /F1 10 Tf 10 10 Td (BEFORE) Tj (UNCLOSED", "BEFORE")]
        [InlineData("BT /F1 10 Tf (BEFORE) Tj <<< ] ] >> (AFTERBROKEN) Tj ET", "BEFORE")]
        public void Malformed_content_keeps_what_could_be_read(string content, string expected)
        {
            // int に収まらない番号のオブジェクトも混ぜる
            var bytes = Latin1.GetBytes(Latin1.GetString(OnePage(content).Build()) + "\n9999999999 0 obj << /Huge true >> endobj\n");

            var result = Extract(bytes);

            Assert.Contains(expected, result.Text);
        }

        [Fact]
        public void Char_cap_marks_limited_and_truncates()
        {
            var pdf = OnePage("BT /F1 10 Tf 10 10 Td (0123456789ABCDEF) Tj ET").Build();

            var result = Extract(pdf, maxChars: 10);

            Assert.True(result.Limited);
            Assert.Equal("0123456789", result.Text);
        }

        [Fact]
        public void Highly_compressed_stream_stops_at_the_expansion_cap()
        {
            var bomb = new byte[70 * 1024 * 1024]; // 70MBのゼロ（PDFでは空白扱い）を圧縮すると、70KB程度になる
            var big = new PdfBuilder()
                .Obj(1, "<< /Type /Catalog /Pages 2 0 R >>")
                .Obj(2, "<< /Type /Pages /Kids [3 0 R] /Count 1 /Resources << /Font << /F1 5 0 R >> >> >>")
                .Obj(3, "<< /Type /Page /Parent 2 0 R /Contents [4 0 R 6 0 R] >>")
                .Stream(4, "<< >>", "BT /F1 10 Tf 10 10 Td (BEFOREBOMB) Tj ET")
                .Obj(5, Helvetica)
                .Stream(6, "<< >>", bomb, flate: true)
                .Build();
            Assert.True(big.Length < 1024 * 1024);

            var watch = Stopwatch.StartNew();
            var result = Extract(big);

            Assert.True(result.Limited);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), watch.Elapsed.ToString());
        }

        [Fact]
        public async System.Threading.Tasks.Task Self_referencing_forms_stop_at_the_depth_and_work_caps()
        {
            var calls = string.Concat(Enumerable.Repeat("/Fm1 Do ", 200));
            var pdf = new PdfBuilder()
                .Obj(1, "<< /Type /Catalog /Pages 2 0 R >>")
                .Obj(2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>")
                .Obj(3, "<< /Type /Page /Parent 2 0 R /Resources << /Font << /F1 5 0 R >> /XObject << /Fm1 6 0 R >> >> /Contents 4 0 R >>")
                .Stream(4, "<< >>", "/Fm1 Do")
                .Obj(5, Helvetica)
                .Stream(6, "<< /Type /XObject /Subtype /Form /Resources << /XObject << /Fm1 6 0 R >> >> >>", calls + "q Q")
                .Build();

            // 文字が無いので文字数の上限には当たらない。200^4回の呼び出しになる前に、処理量の上限で止まること。
            var task = System.Threading.Tasks.Task.Run(() => Extract(pdf));
            var finished = await System.Threading.Tasks.Task.WhenAny(task, System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(60)));
            Assert.True(finished == task, "処理量の上限で止まらなかった");
            Assert.True((await task).Limited);
        }

        [Fact]
        public void Store_search_finds_words_inside_pdfs_and_reports_unreadable_and_broken_ones()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Path.Combine(t.Path, "store"));
                var japanese = JapanesePage("BT /F2 10 Tf 100 700 Td <00010002> Tj ET BT /F2 10 Tf 120 700 Td [<0010> <0011>] TJ ET").Build();
                var hit = Receive(t, store, "ダミー図面.pdf", japanese);
                Receive(t, store, "暗号化.pdf", OnePage("BT /F1 10 Tf (SECRET) Tj ET").Obj(9, "<< >>").TrailerExtra(" /Encrypt 9 0 R").Build());
                Receive(t, store, "壊れた.pdf", Encoding.ASCII.GetBytes("%PDF-1.4\nbroken"));
                Receive(t, store, "拡張子だけ.pdf", Encoding.ASCII.GetBytes("not a pdf"));
                Receive(t, store, "スキャン.pdf", OnePage("q 100 0 0 100 0 0 cm /Im1 Do Q").Build()); // 文字の無いPDF

                var result = store.SearchText("試作程表");

                Assert.Equal(hit.Id, Assert.Single(result.Hits).ReceiptId);
                Assert.Contains("試作程表", result.Hits[0].Snippet);
                Assert.Equal(3, result.FilenameOnly); // 暗号化、中身がPDFでないもの、文字の無いもの
                Assert.Contains(result.Errors, e => e.StartsWith("壊れた.pdf", StringComparison.Ordinal));
                Assert.Single(result.Errors);
                Assert.Equal(japanese, File.ReadAllBytes(store.OriginalPath(hit.Id)));
                Assert.Empty(store.SearchText("SECRET").Hits);
            }
        }

        private static DocumentReceipt Receive(TempDir t, LocalDocumentStore store, string name, byte[] content)
        {
            var path = Path.Combine(t.Path, name);
            File.WriteAllBytes(path, content);
            return store.Receive(path, Guid.NewGuid(), DateTimeOffset.UtcNow);
        }

        private static Encoding CodePagesEncoding(int codePage)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(codePage);
        }
    }
}
