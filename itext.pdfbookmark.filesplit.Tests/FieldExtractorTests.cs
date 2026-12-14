using itext.pdfbookmark.filesplit.Pdf.Extraction;

namespace itext.pdfbookmark.filesplit.Tests
{
    public sealed class FieldExtractorTests : IDisposable
    {
        private readonly TempDir _dir = new();

        public void Dispose() => _dir.Dispose();

        private static ExtractDefinition Parse(string text) => ExtractFieldFile.Parse(new StringReader(text), "fields.txt", 1f);

        /// <summary>
        /// Key = value region of <see cref="TestPdfs.WithTextAt"/>; PageNo = number in the "body page N" text on page 2
        /// of the record; Far = page 3 of the record.
        /// </summary>
        private static ExtractDefinition Fields() => Parse($"""
            1:{TestPdfs.ValueRegion} | Key
            2:30,400,330,60 | PageNo | page\s+(?<value>\d+)
            3:30,400,330,60 | Far | page\s+(?<value>\d+)
            """);

        private static ExtractResult Run(string input, string? recordBy = null, ExtractDefinition? definition = null, CancellationToken? token = null) =>
            FieldExtractor.Run(new ExtractOptions { Input = input, Definition = definition ?? Fields(), RecordBy = recordBy, MaxDegreeOfParallelism = 2 },
                token ?? TestContext.Current.CancellationToken);

        [Fact]
        public void Run_SingleFile_OneRecordWithFieldsFromTheirPages()
        {
            string pdf = TestPdfs.WithTextAt(_dir.File("a.pdf"), "ACC-1", null, "ACC-2", null, null);

            var result = Run(pdf);

            var record = Assert.Single(result.Records);
            Assert.Equal((1, 1, 5), (record.Record, record.StartPage, record.EndPage));
            Assert.Equal(["ACC-1", "2", "3"], record.Values);
            Assert.Equal(new FieldHit(1, 2), record.Hits[1]);
            Assert.Empty(result.Failures);
            Assert.Equal([1, 1, 1], result.FoundPerField(3));
        }

        [Fact]
        public void Run_RecordBy_StartsRecordOnEveryKeyPageAndSkipsLeadingPages()
        {
            string pdf = TestPdfs.WithTextAt(_dir.File("letters.pdf"), null, "ACC-1", null, "ACC-2", null, null);

            var result = Run(pdf, recordBy: "key");

            Assert.Equal(1, result.LeadingPagesSkipped);
            Assert.Equal(2, result.Records.Count);
            Assert.Equal((2, 3), (result.Records[0].StartPage, result.Records[0].EndPage));
            Assert.Equal(["ACC-1", "3", null], result.Records[0].Values);      // page 3 of record 1 is past its last page
            Assert.Null(result.Records[0].Hits[2]);
            Assert.Equal((4, 6), (result.Records[1].StartPage, result.Records[1].EndPage));
            Assert.Equal(["ACC-2", "5", "6"], result.Records[1].Values);
            Assert.Equal(2, result.Records[1].Record);
        }

        [Fact]
        public void Run_RecordByWithoutMatches_NoRecords()
        {
            string pdf = TestPdfs.WithTextAt(_dir.File("none.pdf"), null, null);

            var result = Run(pdf, recordBy: "Key");

            Assert.Empty(result.Records);
            Assert.Empty(result.Failures);
        }

        [Fact]
        public void Run_RecordByUnknownNotOnPageOneOrFallback_Throws()
        {
            string pdf = TestPdfs.WithTextAt(_dir.File("x.pdf"), "A");
            var twoLines = Parse($"1:{TestPdfs.ValueRegion} | Key\n1:1,2,3,4 | Key");
            var range = Parse($"1-2:{TestPdfs.ValueRegion} | Key");

            Assert.Throws<ArgumentException>(() => Run(pdf, recordBy: "Nope"));
            Assert.Throws<ArgumentException>(() => Run(pdf, recordBy: "PageNo"));
            Assert.Throws<ArgumentException>(() => Run(pdf, recordBy: "Key", definition: twoLines));
            Assert.Throws<ArgumentException>(() => Run(pdf, recordBy: "Key", definition: range));
        }

        [Fact]
        public void Run_Folder_OneRecordPerFileInNameOrderAndReportsBrokenFiles()
        {
            string folder = _dir.File("in");
            Directory.CreateDirectory(folder);
            TestPdfs.WithTextAt(Path.Combine(folder, "b.pdf"), "B-1", null);
            TestPdfs.WithTextAt(Path.Combine(folder, "a.pdf"), "A-1");
            File.WriteAllText(Path.Combine(folder, "c.pdf"), "not a pdf");

            var result = Run(folder);

            Assert.Equal(3, result.Files);
            Assert.Equal(["a.pdf", "b.pdf"], result.Records.Select(r => Path.GetFileName(r.File)));
            Assert.Null(result.Records[0].Values[1]);   // a.pdf has 1 page: PageNo (page 2) is empty
            Assert.Equal("c.pdf", Path.GetFileName(Assert.Single(result.Failures).File));
        }

        [Fact]
        public void Run_Cancelled_ReturnsCancelledWithoutRecords()
        {
            string pdf = TestPdfs.WithTextAt(_dir.File("c.pdf"), "A");
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();

            var result = Run(pdf, token: cancel.Token);

            Assert.True(result.Cancelled);
            Assert.Empty(result.Records);
        }

        [Fact]
        public void Run_ThaiText_BrokenSaraAmFixed()
        {
            string pdf = TestPdfs.WithThaiLines(_dir.File("thai.pdf"), "เรียน คุณสมชาย", "ยอดชําระ 100 บาท");
            var definition = Parse("""
                1:40,88,400,16 | Name | ^เรียน\s+(?<value>.+)
                1:40,118,400,16 | Amount
                """);

            var record = Assert.Single(Run(pdf, definition: definition).Records);

            Assert.Equal("คุณสมชาย", record.Values[0]);
            Assert.Equal("ยอดชำระ 100 บาท", record.Values[1]);
        }

        [Fact]
        public void Run_MultiPageLastAndFallbackFields_FirstValueWins()
        {
            // receipt on page 2 of a.pdf; total on the last page (3 vs 2 pages); account at the 1st position in a.pdf, 2nd in b.pdf
            string folder = _dir.File("multi");
            Directory.CreateDirectory(folder);
            TestPdfs.WithText(Path.Combine(folder, "a.pdf"), (1, 50, 100, "ACC 111"), (2, 400, 50, "R12345678"), (3, 300, 700, "TOTAL 30.00"));
            TestPdfs.WithText(Path.Combine(folder, "b.pdf"), (1, 400, 50, "R87654321"), (2, 300, 700, "TOTAL 20.00"), (2, 50, 300, "ACC 222"));
            var definition = Parse("""
                1-3:390,40,150,15 | Receipt | R\d{8}
                last:290,690,200,15 | Total | [\d.]+$
                1:40,90,200,15 | Acct | ACC\s+(?<value>\d+)
                *:40,290,200,15 | Acct | ACC\s+(?<value>\d+)
                """);

            var records = Run(folder, definition: definition).Records;

            Assert.Equal(["R12345678", "30.00", "111"], records[0].Values);
            Assert.Equal(new FieldHit(0, 2), records[0].Hits[0]);
            Assert.Equal(["R87654321", "20.00", "222"], records[1].Values);
            Assert.Equal(new FieldHit(3, 2), records[1].Hits[2]);   // fallback line found it on page 2
        }

        [Fact]
        public void Run_TableWithRecordBy_RowsPerRecord()
        {
            string pdf = TestPdfs.WithText(_dir.File("t.pdf"),
                (1, 45, 50, "Letter A"), (1, 45, 115, "1"), (1, 85, 115, "Apple"), (2, 45, 115, "2"), (2, 85, 115, "Pear"),
                (3, 45, 50, "Letter B"), (3, 45, 115, "1"), (3, 85, 115, "Fig"));
            var definition = Parse("""
                1:40,40,200,15 | Letter | ^Letter\s+(?<value>\w+)
                table Items | *:40,90,250,200 | No=40, Item=80 | No | ^\d+$
                """);

            var result = Run(pdf, recordBy: "Letter", definition: definition);

            Assert.Equal(2, result.Records.Count);
            Assert.Equal(["Apple", "Pear"], result.Records[0].Tables[0].Select(r => r.Cells[1]));
            Assert.Equal([1, 2], result.Records[0].Tables[0].Select(r => r.Page));
            Assert.Equal("Fig", Assert.Single(result.Records[1].Tables[0]).Cells[1]);
            Assert.Equal([(3, 0)], result.TableStats(1));
        }

        [Fact]
        public void ReadRegionTexts_ReturnsRawTextWhereFoundOrFirstPage()
        {
            string pdf = TestPdfs.WithTextAt(_dir.File("r.pdf"), "ACC-1", null);
            var definition = Fields();
            var records = Run(pdf, definition: definition).Records;

            var texts = Assert.Single(FieldExtractor.ReadRegionTexts(pdf, definition, records));

            Assert.Contains("body page 2", texts[1]);
            Assert.Null(texts[2]);   // page 3 does not exist
        }
    }
}
