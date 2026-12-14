using System.Text;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;
using itext.pdfbookmark.filesplit.Cli;
using itext.pdfbookmark.filesplit.Commands;

namespace itext.pdfbookmark.filesplit.Tests
{
    /// <summary>รันคำสั่งจริงกับไฟล์ PDF ที่สร้างขึ้นในเทสต์ (end-to-end ผ่าน ParsedArgs เหมือนผู้ใช้พิมพ์)</summary>
    public sealed class CommandIntegrationTests : IDisposable
    {
        private readonly TempDir _dir = new();
        private readonly string _bigPdf;

        public CommandIntegrationTests()
        {
            _bigPdf = TestPdfs.WithBookmarks(_dir.File("big.pdf"), "ArchiveFilename",
                ("A001", 2), ("A002", 1), ("A001", 1), ("CON", 2));
        }

        public void Dispose() => _dir.Dispose();

        private static int Run(string command, params string[] tokens) =>
            CommandRunner.Execute(CommandCatalog.Find(command)!, Args.For(command, tokens));

        private static readonly string[] ExpectedFiles = { "A001.pdf", "A001_2.pdf", "A002.pdf", "_CON.pdf" };

        // ------------------------------------------------------------------ split

        [Fact]
        public void Split_ByBookmark_CreatesOneFilePerChild()
        {
            string output = _dir.File("split");
            Assert.Equal(ExitCodes.Success, Run("split", "-i", _bigPdf, "-o", output, "--threads", "2", "--chunk-size", "2"));

            var files = Directory.GetFiles(output).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();
            Assert.Equal(ExpectedFiles, files);
            Assert.Equal(2, TestPdfs.PageCount(Path.Combine(output, "A001.pdf")));
            Assert.Equal(2, TestPdfs.PageCount(Path.Combine(output, "_CON.pdf")));
        }

        [Fact]
        public void Split_DryRunExportsIndex_ThenIndexFileModeUsesIt()
        {
            string index = _dir.File("plan.csv");
            Assert.Equal(ExitCodes.Success, Run("split", "-i", _bigPdf, "-o", _dir.File("unused"), "--dry-run", "--export-index", index));
            Assert.False(Directory.Exists(_dir.File("unused")));
            Assert.Contains("A002.pdf", File.ReadAllText(index));

            string output = _dir.File("from-index");
            Assert.Equal(ExitCodes.Success, Run("split", "-i", _bigPdf, "-o", output, "--index-file", index));
            Assert.Equal(4, Directory.GetFiles(output).Length);
        }

        [Fact]
        public void Split_MistypedInputFolder_ReturnsErrorWithoutCreatingOutput()
        {
            string output = _dir.File("never");

            Assert.Equal(ExitCodes.Error, Run("split", "-i", _dir.File("no-such-folder"), "-o", output, "--file-pattern", "*.pdf"));
            Assert.False(Directory.Exists(output));
        }

        [Fact]
        public void Split_BookmarkPathAndMissingBookmark()
        {
            Assert.Equal(ExitCodes.Error, Run("split", "-i", _bigPdf, "-o", _dir.File("none"), "-b", "Nope"));
            Assert.Equal(ExitCodes.Error, Run("split", "-i", _bigPdf, "-o", _dir.File("leaf"), "-b", "ArchiveFilename.A002"));
        }

        [Fact]
        public void Split_InvalidIndexFile_ReturnsInvalidArguments()
        {
            string index = _dir.Write("bad.csv", "x.pdf,1,1\ny.pdf,abc,1\n");   // บรรทัดแรกที่ไม่ใช่ตัวเลขถือเป็น header จึงใส่แถวดีก่อน
            Assert.Equal(ExitCodes.InvalidArguments, Run("split", "-i", _bigPdf, "-o", _dir.File("o"), "--index-file", index));
        }

        // ------------------------------------------------------------------ watermark

        [Fact]
        public void Watermark_StampsSelectedPages()
        {
            string output = _dir.File("wm.pdf");
            Assert.Equal(ExitCodes.Success, Run("watermark", "-i", _bigPdf, "-o", output, "--text", "CONF {page}/{pages}\\n{file}", "--pages", "1-2,4-", "--opacity", "0.5"));
            Assert.Equal(TestPdfs.PageCount(_bigPdf), TestPdfs.PageCount(output));

            string tiled = _dir.File("tile.pdf");
            Assert.Equal(ExitCodes.Success, Run("watermark", "-i", _bigPdf, "-o", tiled, "--text", "T", "--position", "tile", "--behind"));
            Assert.True(File.Exists(tiled));
        }

        [Fact]
        public void Watermark_Tile_DrawsTextOnceAndReusesItOnEveryPage()
        {
            string output = _dir.File("tile-reuse.pdf");
            Assert.Equal(ExitCodes.Success, Run("watermark", "-i", _bigPdf, "-o", output, "--text", "CONF", "--position", "tile", "--font-size", "10", "--tile-gap", "10"));

            using var pdf = new PdfDocument(new PdfReader(output));
            int[] first = WatermarkForms(pdf.GetPage(1));
            Assert.Single(first);
            Assert.Equal(first, WatermarkForms(pdf.GetPage(2)));                   // object เดียวกันทั้งเอกสาร

            string content = Encoding.Latin1.GetString(pdf.GetPage(1).GetContentBytes());
            Assert.True(content.Split(" Do").Length - 1 > 10, "tile ต้องวางซ้ำหลายจุด");
        }

        [Fact]
        public void Watermark_PageVariable_RendersEachPageNumber()
        {
            string output = _dir.File("wm-page.pdf");
            Assert.Equal(ExitCodes.Success, Run("watermark", "-i", _bigPdf, "-o", output, "--text", "WM {page}/{pages}", "--rotation", "0", "--opacity", "1"));

            using var pdf = new PdfDocument(new PdfReader(output));
            int pages = pdf.GetNumberOfPages();
            for (int p = 1; p <= pages; p++)
            {
                Assert.Contains($"WM {p}/{pages}", PdfTextExtractor.GetTextFromPage(pdf.GetPage(p)));
            }
        }

        /// <summary>เลข object ของ XObject ทั้งหมดในหน้า (หน้าในเทสต์ไม่มี XObject เดิม จึงเป็นของลายน้ำล้วน)</summary>
        private static int[] WatermarkForms(PdfPage page)
        {
            var xObjects = page.GetResources().GetResource(PdfName.XObject);
            return xObjects.KeySet().Select(k => xObjects.Get(k).GetIndirectReference().GetObjNumber()).ToArray();
        }

        [Theory]
        [InlineData("--position", "middle")]
        [InlineData("--pages", "5-2")]
        [InlineData("--opacity", "2")]
        public void Watermark_InvalidOptions(string option, string value)
        {
            int code = Run("watermark", "-i", _bigPdf, "-o", _dir.File("bad.pdf"), "--text", "T", option, value);
            Assert.NotEqual(ExitCodes.Success, code);
        }

        // ------------------------------------------------------------------ encrypt / decrypt

        [Fact]
        public void EncryptThenDecrypt_RoundTrip()
        {
            string encrypted = _dir.File("enc.pdf");
            Assert.Equal(ExitCodes.Success, Run("encrypt", "-i", _bigPdf, "-o", encrypted, "--owner-password", "own", "--user-password", "usr", "--permissions", "print,copy", "--algorithm", "aes128"));
            Assert.Equal(TestPdfs.PageCount(_bigPdf), TestPdfs.PageCount(encrypted, "usr"));

            Assert.Equal(ExitCodes.Success, Run("decrypt", "-i", encrypted, "--info", "--password", "own"));
            Assert.Equal(ExitCodes.InvalidArguments, Run("decrypt", "-i", encrypted, "--info"));

            string decrypted = _dir.File("dec.pdf");
            Assert.Equal(ExitCodes.Success, Run("decrypt", "-i", encrypted, "-o", decrypted, "--password", "own"));
            Assert.Equal(TestPdfs.PageCount(_bigPdf), TestPdfs.PageCount(decrypted));
        }

        [Fact]
        public void Decrypt_WithUserPassword_FailsAndLeavesNoOutput()
        {
            string encrypted = _dir.File("enc2.pdf");
            Assert.Equal(ExitCodes.Success, Run("encrypt", "-i", _bigPdf, "-o", encrypted, "--owner-password", "own", "--user-password", "usr"));

            string output = _dir.File("never.pdf");
            Assert.Equal(ExitCodes.Error, Run("decrypt", "-i", encrypted, "-o", output, "--password", "usr"));
            Assert.False(File.Exists(output));   // ไฟล์ที่สร้างไม่สำเร็จต้องถูกลบ (ไม่ค้าง handle)
        }

        [Fact]
        public void Encrypt_Variants()
        {
            Assert.Equal(ExitCodes.Success, Run("encrypt", "-i", _bigPdf, "-o", _dir.File("e1.pdf"), "--password", "same"));
            Assert.Equal(ExitCodes.Success, Run("encrypt", "-i", _bigPdf, "-o", _dir.File("e2.pdf"), "--owner-password", "o", "--no-user-password", "--algorithm", "aes128", "--no-encrypt-metadata"));
            Assert.Equal(ExitCodes.InvalidArguments, Run("encrypt", "-i", _bigPdf, "-o", _dir.File("rc4.pdf"), "--password", "x", "--algorithm", "rc4"));
            Assert.False(File.Exists(_dir.File("rc4.pdf")));
            Assert.Equal(ExitCodes.Success, Run("decrypt", "-i", _dir.File("e2.pdf"), "--info"));
            Assert.Equal(ExitCodes.InvalidArguments, Run("encrypt", "-i", _bigPdf));
            Assert.Equal(ExitCodes.InvalidArguments, Run("encrypt", "-i", _bigPdf, "--password", "x", "--algorithm", "des"));
            Assert.Equal(ExitCodes.InvalidArguments, Run("decrypt", "-i", _bigPdf));
        }

        // ------------------------------------------------------------------ redact

        [Fact]
        public void Redact_ListPreviewAndRedactWithReport()
        {
            Assert.Equal(ExitCodes.Success, Run("redact", "-i", _bigPdf, "--list", "--preset", "email", "--regex", "CN-\\d{4}-\\d{6}", "--area", "1:0,0,200,50", "--preview-pages", "all"));

            string preview = _dir.File("prev.pdf");
            Assert.Equal(ExitCodes.Success, Run("redact", "-i", _bigPdf, "-o", preview, "--preview", "--preset", "email", "--preview-pages", "1-3"));
            Assert.True(File.Exists(preview));

            string redacted = _dir.File("red.pdf");
            string report = _dir.File("rep.csv");
            Assert.Equal(ExitCodes.Success, Run("redact", "-i", _bigPdf, "-o", redacted, "--preset", "email", "--report", report, "--ignore-case", "--units", "mm"));
            Assert.True(File.Exists(redacted));
            Assert.Contains("user@example.com", File.ReadAllText(report));
        }

        /// <summary>Broken sara am ("ํ" + "า") as written by legacy Thai fonts — pdfSweep's own regex strategy never matches it.</summary>
        private const string BrokenThaiAmount = "ยอด จํานวนเงิน 2,583.00";

        [Fact]
        public void Redact_BrokenThaiSaraAm_RemovedFromOutputAndReported()
        {
            string input = TestPdfs.WithThaiLines(_dir.File("th.pdf"), BrokenThaiAmount, "ลูกค้า ทดสอบ");
            string output = _dir.File("th-red.pdf");
            string report = _dir.File("th-rep.csv");

            Assert.Equal(ExitCodes.Success, Run("redact", "-i", input, "-o", output, "--regex", "จำนวนเงิน", "--report", report));

            string text = ExtractText(output);
            Assert.DoesNotContain("นวนเงิน", text);
            Assert.Contains("2,583.00", text);
            Assert.Contains("ลูกค้า", text);
            Assert.Contains("\"จำนวนเงิน\"", File.ReadAllText(report));   // report shows normalized text
        }

        [Fact]
        public void Redact_Probe_PrintsMatchAreaWithoutCreatingFiles()
        {
            string input = TestPdfs.WithThaiLines(_dir.File("th.pdf"), BrokenThaiAmount);
            var before = Directory.GetFiles(_dir.Path).Length;
            var console = Console.Out;
            using var captured = new StringWriter();
            Console.SetOut(captured);
            try
            {
                Assert.Equal(ExitCodes.Success, Run("redact", "-i", input, "--probe", "1", "--regex", "จำนวนเงิน", "--preset", "email"));
            }
            finally
            {
                Console.SetOut(console);
            }

            string printed = captured.ToString();
            Assert.Contains("จำนวนเงิน", printed);
            Assert.Contains("--area 1:", printed);
            Assert.Equal(before, Directory.GetFiles(_dir.Path).Length);
        }

        [Fact]
        public void Redact_ProbeOnFolder_ReturnsInvalidArguments()
        {
            Assert.Equal(ExitCodes.InvalidArguments, Run("redact", "-i", _dir.Path, "--probe", "1"));
        }

        private static string ExtractText(string pdf)
        {
            using var document = new PdfDocument(new PdfReader(pdf));
            return PdfTextExtractor.GetTextFromPage(document.GetPage(1));
        }

        [Fact]
        public void Redact_InvalidUsage()
        {
            Assert.Equal(ExitCodes.InvalidArguments, Run("redact", "-i", _bigPdf, "-o", _dir.File("x.pdf")));                       // ไม่มีกฎ
            Assert.Equal(ExitCodes.InvalidArguments, Run("redact", "-i", _bigPdf, "--list", "--preview", "--regex", "a"));          // ใช้คู่กันไม่ได้
            Assert.Equal(ExitCodes.InvalidArguments, Run("redact", "-i", _bigPdf, "--list", "--regex", "(abc"));                    // regex ผิด
        }

        // ------------------------------------------------------------------ pdf2html / html2pdf / pdf2data

        [Fact]
        public void Pdf2Html_WritesSelectedPages()
        {
            string html = _dir.File("out.html");
            Assert.Equal(ExitCodes.Success, Run("pdf2html", "-i", _bigPdf, "-o", html, "--pages", "2"));
            Assert.Contains("A001 page 1", File.ReadAllText(html));

            string folder = Directory.CreateDirectory(_dir.File("htmlout")).FullName;
            Assert.Equal(ExitCodes.Success, Run("pdf2html", "-i", _bigPdf, "-o", folder));
            Assert.True(File.Exists(Path.Combine(folder, "big.html")));
        }

        [Fact]
        public void Html2Pdf_FileMode()
        {
            string html = _dir.Write("page.html", "<html><body><h1>Title</h1><p>Hello</p></body></html>");
            Assert.Equal(ExitCodes.Success, Run("html2pdf", "-i", html, "--bookmarks"));
            Assert.True(File.Exists(_dir.File("page.pdf")));
            Assert.Equal(ExitCodes.InvalidArguments, Run("html2pdf", "-o", "x"));   // ไม่ได้ระบุโหมด
        }

        [Fact]
        public void Html2Pdf_TemplateMode_WithDetailAndPaging()
        {
            string template = Directory.CreateDirectory(_dir.File("tpl")).FullName;
            File.WriteAllText(Path.Combine(template, "template.json"), """
            {
              "fileName": "{{ Id }}.pdf",
              "data": { "key": "Id", "columnTypes": { "Amount": "decimal" } },
              "sections": [
                { "name": "cover", "file": "cover.html" },
                { "name": "lines", "file": "lines.html", "skipWhenEmpty": "Lines",
                  "paging": { "items": "Lines", "rowsPerPage": 2, "sumFields": ["Amount"] } }
              ],
              "pageNumber": { "format": "{page}/{pages}", "position": "bottom-center" }
            }
            """);
            File.WriteAllText(Path.Combine(template, "cover.html"), "<p>{{ Name | html.escape }} total {{ grand_total.Amount }}</p>");
            File.WriteAllText(Path.Combine(template, "lines.html"), "{{ for page in pages }}<div>{{ for r in page.rows }}<p>{{ r.Amount }}</p>{{ end }}</div>{{ end }}");
            string master = _dir.Write("master.csv", "Id,Name\nA1,Alice\nA2,Bob\n");
            string detail = _dir.Write("detail.csv", "Id,Amount\nA1,10\nA1,20\nA1,30\n");

            string output = _dir.File("docs");
            Assert.Equal(ExitCodes.Success, Run("html2pdf", "--template", template, "--data", master, "--detail", $"Lines={detail}", "-o", output, "--save-html"));
            Assert.True(File.Exists(Path.Combine(output, "A1.pdf")));
            Assert.True(File.Exists(Path.Combine(output, "A2.pdf")));
            Assert.True(Directory.Exists(Path.Combine(output, "_html")));

            Assert.Equal(ExitCodes.Success, Run("html2pdf", "--template", template, "--data", master, "--detail", $"Lines={detail}", "-o", _dir.File("dry"), "--dry-run", "--limit", "1", "--data-sorted"));
            Assert.Equal(ExitCodes.InvalidArguments, Run("html2pdf", "--template", template, "-o", output));                 // ไม่มี --data
            Assert.Equal(ExitCodes.Error, Run("html2pdf", "--template", _dir.Path, "--data", master, "-o", output));            // ไม่มี template.json
        }

        [Fact]
        public void Pdf2Data_ValidatesArguments()
        {
            Assert.Equal(ExitCodes.InvalidArguments, Run("pdf2data", "--template", "t.pdf", "-i", _bigPdf, "--format", "yaml"));
            Assert.Equal(ExitCodes.Error, Run("pdf2data", "--template", _dir.File("missing.pdf"), "-i", _bigPdf, "-o", _dir.File("o.json")));
        }

        [Fact]
        public void Pdf2Data_NoTemplateWithoutProbe_ReturnsInvalidArguments()
        {
            Assert.Equal(ExitCodes.InvalidArguments, Run("pdf2data", "-i", _bigPdf));
        }

        [Fact]
        public void Pdf2Data_ProbeWithoutTemplate_PrintsLinesWithoutFiles()
        {
            int before = Directory.GetFiles(_dir.Path).Length;
            var console = Console.Out;
            using var captured = new StringWriter();
            Console.SetOut(captured);
            try
            {
                Assert.Equal(ExitCodes.Success, Run("pdf2data", "-i", _bigPdf, "--probe", "2", "--units", "mm"));
            }
            finally
            {
                Console.SetOut(console);
            }

            Assert.Contains("CN-2026-000123", captured.ToString());
            Assert.Equal(before, Directory.GetFiles(_dir.Path).Length);
        }

        [Theory]
        [InlineData("all")]
        [InlineData("*")]
        public void Pdf2Data_ProbeAllPages_PrintsEveryPage(string pages)
        {
            var console = Console.Out;
            using var captured = new StringWriter();
            Console.SetOut(captured);
            try
            {
                Assert.Equal(ExitCodes.Success, Run("pdf2data", "-i", _bigPdf, "--probe", pages));
            }
            finally
            {
                Console.SetOut(console);
            }

            string printed = captured.ToString();
            Assert.Contains("--- page 1 ", printed);
            Assert.Contains("--- page 2 ", printed);
        }

        // ------------------------------------------------------------------ extract

        private string ExtractFieldFile(string content = "1:" + TestPdfs.ValueRegion + " | Key\n2:30,400,330,60 | PageNo | page\\s+(?<value>\\d+)\n")
        {
            string path = _dir.File("fields.txt");
            File.WriteAllText(path, content);
            return path;
        }

        private static string CaptureConsole(Func<int> action, out int exitCode)
        {
            var console = Console.Out;
            using var captured = new StringWriter();
            Console.SetOut(captured);
            try
            {
                exitCode = action();
            }
            finally
            {
                Console.SetOut(console);
            }
            return captured.ToString();
        }

        [Fact]
        public void Extract_Folder_WritesCsvAndXlsx()
        {
            string input = _dir.File("letters");
            Directory.CreateDirectory(input);
            TestPdfs.WithTextAt(Path.Combine(input, "a.pdf"), "ACC-1", null);
            TestPdfs.WithTextAt(Path.Combine(input, "b.pdf"), "ACC-2", null);
            string output = _dir.File("out") + Path.DirectorySeparatorChar;

            Assert.Equal(ExitCodes.Success, Run("extract", "-i", input, "--fields", ExtractFieldFile(), "-o", output, "--format", "csv,xlsx", "-t", "2"));

            var lines = File.ReadAllLines(Path.Combine(output, "extract.csv"));
            Assert.Equal(["file,record,start_page,end_page,Key,PageNo", "a.pdf,1,1,2,ACC-1,2", "b.pdf,1,1,2,ACC-2,2"], lines);
            Assert.True(File.Exists(Path.Combine(output, "extract.xlsx")));
        }

        [Fact]
        public void Extract_RecordBy_WritesOneRowPerLetter()
        {
            string pdf = TestPdfs.WithTextAt(_dir.File("all.pdf"), "ACC-1", null, "ACC-2", null);
            string output = _dir.File("rows.json");

            Assert.Equal(ExitCodes.Success, Run("extract", "-i", pdf, "--fields", ExtractFieldFile(), "-o", output, "--record-by", "Key"));

            string json = File.ReadAllText(output);
            Assert.Contains("\"start_page\": 3", json);
            Assert.Contains("\"PageNo\": \"4\"", json);
        }

        [Fact]
        public void Extract_ProbeWithoutFields_PrintsFieldFileLines()
        {
            string pdf = TestPdfs.WithTextAt(_dir.File("p.pdf"), "ACC-1", "ACC-2");

            string printed = CaptureConsole(() => Run("extract", "-i", pdf, "--probe", "all"), out int exit);

            Assert.Equal(ExitCodes.Success, exit);
            Assert.Matches(@"  1:[\d.]+,[\d.]+,[\d.]+,[\d.]+\s+\| ACC-1", printed);
            Assert.Contains("  2:", printed);
        }

        [Fact]
        public void Extract_ProbeWithFields_PrintsValuesAndRegionText()
        {
            string pdf = TestPdfs.WithTextAt(_dir.File("p.pdf"), "ACC-1", null, "ACC-2", null);
            string fields = ExtractFieldFile();
            int before = Directory.GetFiles(_dir.Path).Length;

            string printed = CaptureConsole(() => Run("extract", "-i", pdf, "--fields", fields, "--record-by", "Key", "--probe", "3-4"), out int exit);

            Assert.Equal(ExitCodes.Success, exit);
            Assert.Contains("record 2 (pages 3-4)", printed);
            Assert.Contains("Key [page 3]", printed);
            Assert.Contains("| 4", printed);                 // PageNo value
            Assert.Contains("body page 4", printed);         // region text shown because the regex took part of it
            Assert.DoesNotContain("record 1 ", printed);
            Assert.Equal(before, Directory.GetFiles(_dir.Path).Length);
        }

        [Fact]
        public void Extract_ProbeNoRecordOnPages_SaysSo()
        {
            string pdf = TestPdfs.WithTextAt(_dir.File("p.pdf"), "ACC-1", null);

            string printed = CaptureConsole(() => Run("extract", "-i", pdf, "--fields", ExtractFieldFile(), "--probe", "2"), out int exit);

            Assert.Equal(ExitCodes.Success, exit);
            Assert.Contains("no record starts", printed);
        }

        private string TablePdf() => TestPdfs.WithText(_dir.File("table.pdf"),
            (1, 45, 50, "INV-1"), (1, 45, 100, "No"), (1, 85, 100, "Item"),
            (1, 45, 115, "1"), (1, 85, 115, "Apple"), (1, 45, 130, "2"), (1, 85, 130, "Pear"));

        private const string TableFields = "1:40,40,200,15 | Invoice\ntable Items | 1:40,90,250,100 | No=40, Item=80 | No | ^\\d+$\n";

        [Fact]
        public void Extract_Table_WritesChildCsv()
        {
            string output = _dir.File("t.csv");

            Assert.Equal(ExitCodes.Success, Run("extract", "-i", TablePdf(), "--fields", ExtractFieldFile(TableFields), "-o", output));

            Assert.Equal(["file,record,start_page,end_page,Invoice", "table.pdf,1,1,1,INV-1"], File.ReadAllLines(output));
            Assert.Equal(["file,record,page,row,No,Item", "table.pdf,1,1,1,1,Apple", "table.pdf,1,1,2,2,Pear"], File.ReadAllLines(_dir.File("t.Items.csv")));
        }

        [Fact]
        public void Extract_ProbeRegion_PrintsWordPositions()
        {
            string pdf = TablePdf();

            string printed = CaptureConsole(() => Run("extract", "-i", pdf, "--probe", "1", "--probe-region", "40,105,250,30"), out int exit);

            Assert.Equal(ExitCodes.Success, exit);
            Assert.Contains("115 | 45:1  85:Apple", printed);
            Assert.Contains("130 | 45:2  85:Pear", printed);
            Assert.DoesNotContain("Item", printed);   // header is above the box
        }

        [Fact]
        public void Extract_ProbeWithTable_PrintsRows()
        {
            string pdf = TablePdf();
            string fields = ExtractFieldFile(TableFields);

            string printed = CaptureConsole(() => Run("extract", "-i", pdf, "--fields", fields, "--probe", "1"), out int exit);

            Assert.Equal(ExitCodes.Success, exit);
            Assert.Contains("table Items: 2 rows — No | Item", printed);
            Assert.Contains("[1] 2 | Pear", printed);
        }

        [Fact]
        public void Extract_ProbeRegionWithoutProbe_ReturnsInvalidArguments()
        {
            Assert.Equal(ExitCodes.InvalidArguments,
                Run("extract", "-i", TablePdf(), "--fields", ExtractFieldFile(TableFields), "-o", _dir.File("x.csv"), "--probe-region", "1,1,10,10"));
        }

        [Fact]
        public void Extract_BadArguments_ReturnInvalidArguments()
        {
            string pdf = TestPdfs.WithTextAt(_dir.File("p.pdf"), "ACC-1");
            string fields = ExtractFieldFile();

            Assert.Equal(ExitCodes.InvalidArguments, Run("extract", "-i", pdf, "-o", _dir.File("r.csv")));                          // no --fields
            Assert.Equal(ExitCodes.InvalidArguments, Run("extract", "-i", pdf, "--fields", fields));                                // no --output-path
            Assert.Equal(ExitCodes.InvalidArguments, Run("extract", "-i", pdf, "--fields", fields, "-o", _dir.File("r.pdf")));       // unknown format
            Assert.Equal(ExitCodes.InvalidArguments, Run("extract", "-i", _dir.Path, "--probe", "1"));                              // probe on folder
            Assert.Equal(ExitCodes.InvalidArguments, Run("extract", "-i", pdf, "--fields", ExtractFieldFile("1:1,2,3 | A"), "--probe", "1"));
            Assert.Equal(ExitCodes.InvalidArguments, Run("extract", "-i", pdf, "--fields", fields, "-o", _dir.File("r.csv"), "--record-by", "Nope"));
        }

        [Fact]
        public void Pdf2Data_ProbeOnFolderOrBadPages_ReturnsInvalidArguments()
        {
            Assert.Equal(ExitCodes.InvalidArguments, Run("pdf2data", "-i", _dir.Path, "--probe", "1"));
            Assert.Equal(ExitCodes.InvalidArguments, Run("pdf2data", "-i", _bigPdf, "--probe", "x-y"));
        }

        [Fact]
        public void Pdf2Data_ProbeWithMissingTemplate_ReturnsError()
        {
            Assert.Equal(ExitCodes.Error, Run("pdf2data", "-i", _bigPdf, "--probe", "1", "--template", _dir.File("missing.pdf")));
        }

        // ------------------------------------------------------------------ settings

        [Fact]
        public void SetLogPath_ShowSetAndReset()
        {
            Assert.Equal(ExitCodes.Success, Run("set-log-path", "--show"));
            Assert.Equal(ExitCodes.Success, Run("set-log-path", "--path", _dir.File("logs"), "--report-path", _dir.File("report")));
            Assert.Equal(ExitCodes.InvalidArguments, Run("set-log-path", "--path", _dir.File("same"), "--report-path", _dir.File("same")));
            Assert.Equal(ExitCodes.InvalidArguments, Run("set-log-path"));
            Assert.Equal(ExitCodes.Success, Run("set-log-path", "--reset"));
        }

        [Fact]
        public void Fonts_ListWithFilter() =>
            Assert.Equal(ExitCodes.Success, Run("fonts", "--filter", "zzz-no-such-font"));
    }
}
