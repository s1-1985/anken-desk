using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using ClosedXML.Excel;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>Office文書（docx/xlsx/pptx）のローカル本文抽出と、保管庫検索への接続。中身はすべてダミー。</summary>
    public sealed class OfficeTextExtractorTests
    {
        private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        private const string S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
        private const string P = "http://schemas.openxmlformats.org/presentationml/2006/main";

        private static byte[] Zip(params (string Name, string Xml)[] parts)
        {
            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    foreach (var part in parts)
                    {
                        using (var w = new StreamWriter(zip.CreateEntry(part.Name).Open(), new UTF8Encoding(false)))
                        {
                            w.Write(part.Xml);
                        }
                    }
                }

                return ms.ToArray();
            }
        }

        private static OfficeTextResult Extract(byte[] bytes, string extension, int maxChars = 131072)
        {
            using (var ms = new MemoryStream(bytes)) return OfficeTextExtractor.Extract(ms, extension, maxChars);
        }

        private static string WordDoc(string body) =>
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?><w:document xmlns:w=\"" + W + "\"><w:body>" + body + "</w:body></w:document>";

        private static string Para(params string[] runs) => "<w:p>" + string.Concat(runs.Select(r => "<w:r><w:t xml:space=\"preserve\">" + r + "</w:t></w:r>")) + "</w:p>";

        [Theory]
        [InlineData(".docx", true)]
        [InlineData(".DOCM", true)]
        [InlineData(".xlsx", true)]
        [InlineData(".xlsm", true)]
        [InlineData(".pptx", true)]
        [InlineData(".pptm", true)]
        [InlineData(".doc", false)]
        [InlineData(".xls", false)]
        [InlineData(".pdf", false)]
        [InlineData("", false)]
        public void Supported_formats_are_only_office_open_xml(string extension, bool expected)
        {
            Assert.Equal(expected, OfficeTextExtractor.IsSupported(extension));
        }

        [Fact]
        public void Word_reads_body_tables_headers_footers_and_keeps_adjacent_runs_and_tabs()
        {
            var body = Para("試作", "日程") + "<w:p><w:r><w:t>左</w:t><w:tab/><w:t>右</w:t></w:r></w:p>"
                + "<w:tbl><w:tr><w:tc>" + Para("表の中のDUMMY-001") + "</w:tc></w:tr></w:tbl>"
                + "<w:p><w:del><w:r><w:delText>削除した文</w:delText></w:r></w:del></w:p>";
            var bytes = Zip(("word/document.xml", WordDoc(body)),
                ("word/header1.xml", "<w:hdr xmlns:w=\"" + W + "\">" + Para("ヘッダーの文") + "</w:hdr>"),
                ("word/footer2.xml", "<w:ftr xmlns:w=\"" + W + "\">" + Para("フッターの文") + "</w:ftr>"));

            var result = Extract(bytes, ".docx");

            Assert.Contains("試作日程", result.Text);
            Assert.Contains("左\t右", result.Text);
            Assert.Contains("表の中のDUMMY-001", result.Text);
            Assert.Contains("ヘッダーの文", result.Text);
            Assert.Contains("フッターの文", result.Text);
            Assert.DoesNotContain("削除した文", result.Text);
            Assert.False(result.Limited);
            Assert.False(result.Unreadable);
        }

        [Fact]
        public void Excel_made_by_closedxml_reads_shared_strings_numbers_and_sheet_names_in_order()
        {
            byte[] bytes;
            using (var book = new XLWorkbook())
            {
                var first = book.AddWorksheet("見積計算");
                first.Cell(1, 1).Value = "品番";
                first.Cell(1, 2).Value = "DUMMY-ABC";
                first.Cell(2, 1).Value = 4711;
                first.Cell(2, 2).FormulaA1 = "\"結合\"&\"文字\"";
                for (var i = 2; i <= 11; i++) book.AddWorksheet("シート" + i).Cell(1, 1).Value = "シート" + i + "の本文";
                using (var ms = new MemoryStream())
                {
                    book.SaveAs(ms);
                    bytes = ms.ToArray();
                }
            }

            var result = Extract(bytes, ".xlsx");

            Assert.Contains("見積計算", result.Text);
            Assert.Contains("品番\tDUMMY-ABC", result.Text);
            Assert.Contains("4711", result.Text);
            Assert.Contains("シート11の本文", result.Text);
            Assert.True(result.Text.IndexOf("シート2の本文", StringComparison.Ordinal) < result.Text.IndexOf("シート10の本文", StringComparison.Ordinal));
        }

        [Fact]
        public void Excel_skips_phonetic_guides_booleans_and_errors_and_reads_inline_strings()
        {
            var shared = "<sst xmlns=\"" + S + "\"><si><t>東京</t><rPh sb=\"0\" eb=\"2\"><t>トウキョウ</t></rPh></si>"
                + "<si><r><t>分割</t></r><r><t>文字</t></r></si><si/></sst>";
            var sheet = "<worksheet xmlns=\"" + S + "\"><sheetData><row r=\"1\">"
                + "<c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"B1\" t=\"s\"><v>1</v></c><c r=\"C1\" t=\"s\"><v>2</v></c><c r=\"D1\" t=\"s\"><v>99</v></c>"
                + "<c r=\"E1\" t=\"b\"><v>1</v></c><c r=\"F1\" t=\"e\"><v>#DIV/0!</v></c>"
                + "<c r=\"G1\" t=\"inlineStr\"><is><t>直接入力</t></is></c></row></sheetData></worksheet>";
            var bytes = Zip(("xl/sharedStrings.xml", shared), ("xl/worksheets/sheet1.xml", sheet));

            var result = Extract(bytes, ".xlsx");

            Assert.Contains("東京", result.Text);
            Assert.DoesNotContain("トウキョウ", result.Text);
            Assert.Contains("分割文字", result.Text);
            Assert.Contains("直接入力", result.Text);
            Assert.DoesNotContain("#DIV/0!", result.Text);
        }

        [Fact]
        public void PowerPoint_reads_slides_in_number_order_and_speaker_notes()
        {
            string Slide(string text) => "<p:sld xmlns:p=\"" + P + "\" xmlns:a=\"" + A + "\"><p:cSld><p:spTree><p:sp><p:txBody>"
                + "<a:p><a:r><a:t>" + text + "</a:t></a:r><a:br/><a:r><a:t>次の行</a:t></a:r></a:p></p:txBody></p:sp></p:spTree></p:cSld></p:sld>";
            var bytes = Zip(("ppt/slides/slide10.xml", Slide("十枚目")), ("ppt/slides/slide2.xml", Slide("二枚目")),
                ("ppt/notesSlides/notesSlide1.xml", Slide("話す内容のメモ")));

            var result = Extract(bytes, ".pptx");

            Assert.True(result.Text.IndexOf("二枚目", StringComparison.Ordinal) < result.Text.IndexOf("十枚目", StringComparison.Ordinal));
            Assert.Contains("二枚目\n次の行", result.Text);
            Assert.Contains("話す内容のメモ", result.Text);
        }

        [Fact]
        public void Password_protected_documents_are_unreadable_not_errors()
        {
            var bytes = new byte[512];
            new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(bytes, 0);

            var result = Extract(bytes, ".docx");

            Assert.True(result.Unreadable);
            Assert.Equal("", result.Text);
        }

        [Fact]
        public void Broken_zip_missing_main_part_and_dtd_are_reported_as_invalid_data()
        {
            Assert.Throws<InvalidDataException>(() => Extract(Encoding.ASCII.GetBytes("PK not really a zip"), ".docx"));
            Assert.Throws<InvalidDataException>(() => Extract(Zip(("word/other.xml", "<x/>")), ".docx"));
            Assert.Throws<InvalidDataException>(() => Extract(Zip(("docProps/app.xml", "<x/>")), ".xlsx"));
            Assert.Throws<InvalidDataException>(() => Extract(Zip(("docProps/app.xml", "<x/>")), ".pptx"));

            // 外部実体（XXE）や実体展開を含むXMLは読まない。
            var dtd = "<?xml version=\"1.0\"?><!DOCTYPE d [<!ENTITY e SYSTEM \"file:///etc/passwd\">]>"
                + "<w:document xmlns:w=\"" + W + "\"><w:body><w:p><w:r><w:t>&e;</w:t></w:r></w:p></w:body></w:document>";
            Assert.Throws<InvalidDataException>(() => Extract(Zip(("word/document.xml", dtd)), ".docx"));
        }

        [Fact]
        public void Character_cap_stops_reading_and_marks_limited()
        {
            var bytes = Zip(("word/document.xml", WordDoc(Para(new string('あ', 50)) + Para("後ろの文"))));

            var result = Extract(bytes, ".docx", maxChars: 20);

            Assert.True(result.Limited);
            Assert.Equal(20, result.Text.Length);
            Assert.DoesNotContain("後ろの文", result.Text);
        }

        [Fact]
        public void Highly_compressed_parts_stop_at_the_expansion_cap_without_throwing()
        {
            // 圧縮すると小さいが、展開すると64MBを超える本文（zip爆弾に相当）。文字数の上限は大きくしても、展開の上限で止まる。
            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                using (var w = new StreamWriter(zip.CreateEntry("word/document.xml").Open(), new UTF8Encoding(false)))
                {
                    // 本文の外（要素の間）に巨大な空白を置く。文字数には数えないため、展開量の上限だけが効く。
                    w.Write("<w:document xmlns:w=\"" + W + "\"><w:body><w:p><w:r><w:t>先頭の文</w:t></w:r>");
                    var chunk = new string(' ', 1024 * 1024);
                    for (var i = 0; i < 70; i++) w.Write(chunk);
                    w.Write("<w:r><w:t>末尾の文</w:t></w:r></w:p></w:body></w:document>");
                }

                Assert.True(ms.Length < 1024 * 1024);
                var result = Extract(ms.ToArray(), ".docx", maxChars: 1048576);
                Assert.True(result.Limited);
                Assert.StartsWith("先頭の文", result.Text);
                Assert.DoesNotContain("末尾の文", result.Text);
            }
        }

        [Fact]
        public void One_huge_text_run_is_read_only_up_to_the_character_cap()
        {
            var bytes = Zip(("word/document.xml", WordDoc("<w:p><w:r><w:t>" + new string('字', 300000) + "</w:t></w:r></w:p>")));

            var result = Extract(bytes, ".docx", maxChars: 1000);

            Assert.True(result.Limited);
            Assert.Equal(1000, result.Text.Length);
        }

        // ---- 保管庫の本文検索への接続 ----

        private static DocumentReceipt Receive(TempDir t, LocalDocumentStore store, string name, byte[] bytes)
        {
            var path = Path.Combine(t.Path, name);
            File.WriteAllBytes(path, bytes);
            return store.Receive(path, Guid.NewGuid(), DateTimeOffset.UtcNow);
        }

        [Fact]
        public void Store_search_finds_words_inside_office_documents_and_leaves_originals_untouched()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Path.Combine(t.Path, "store"));
                var docx = Zip(("word/document.xml", WordDoc(Para("板厚の公差は別紙DUMMY-SPECに従う"))));
                var word = Receive(t, store, "仕様メモ.docx", docx);
                var pptx = Zip(("ppt/slides/slide1.xml", "<p:sld xmlns:p=\"" + P + "\" xmlns:a=\"" + A + "\"><a:p><a:r><a:t>量産立上げ日程</a:t></a:r></a:p></p:sld>"));
                var slide = Receive(t, store, "説明資料.pptx", pptx);
                Receive(t, store, "古い形式.doc", Encoding.ASCII.GetBytes("legacy binary"));

                var hit = store.SearchText("公差 DUMMY-SPEC");
                Assert.Equal(word.Id, Assert.Single(hit.Hits).ReceiptId);
                Assert.Contains("公差", hit.Hits[0].Snippet);
                Assert.Empty(hit.Errors);
                Assert.Equal(1, hit.FilenameOnly); // 旧形式のdocだけがファイル名のみ

                Assert.Equal(slide.Id, Assert.Single(store.SearchText("立上げ").Hits).ReceiptId);
                Assert.Equal(docx, File.ReadAllBytes(Path.Combine(t.Path, "仕様メモ.docx")));
                Assert.Equal(docx, File.ReadAllBytes(store.OriginalPath(word.Id)));
            }
        }

        [Fact]
        public void Store_search_counts_password_protected_as_filename_only_and_broken_as_error()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Path.Combine(t.Path, "store"));
                var locked = new byte[512];
                new byte[] { 0xD0, 0xCF, 0x11, 0xE0 }.CopyTo(locked, 0);
                Receive(t, store, "鍵付き.xlsx", locked);
                Receive(t, store, "壊れた.docx", Encoding.ASCII.GetBytes("PK broken"));
                var ok = Receive(t, store, "正常.docx", Zip(("word/document.xml", WordDoc(Para("検索語ABC")))));

                var result = store.SearchText("検索語ABC");

                Assert.Equal(ok.Id, Assert.Single(result.Hits).ReceiptId);
                Assert.Equal(1, result.FilenameOnly);
                Assert.Contains(result.Errors, e => e.StartsWith("壊れた.docx", StringComparison.Ordinal));
                Assert.Single(result.Errors);
            }
        }

        [Fact]
        public void Same_content_received_as_office_and_text_uses_each_reader_separately()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Path.Combine(t.Path, "store"));
                var docx = Zip(("word/document.xml", WordDoc(Para("中身の語XYZ"))));
                var first = Receive(t, store, "a.docx", docx);
                Receive(t, store, "b.txt", docx); // 同じ内容をテキストとして受領。ZIPのバイト列はテキストとして読めない

                var result = store.SearchText("中身の語XYZ");

                Assert.Equal(first.Id, Assert.Single(result.Hits).ReceiptId);
            }
        }
    }
}
