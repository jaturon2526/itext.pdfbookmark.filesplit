using itext.pdfbookmark.filesplit.Cli;
using itext.pdfbookmark.filesplit.Commands;
using itext.pdfbookmark.filesplit.Pdf;

namespace itext.pdfbookmark.filesplit.Tests
{
    /// <summary>split --split-by text: อ่านค่าในกรอบ จัดกลุ่มหน้า ตั้งชื่อไฟล์จากค่า และ --probe</summary>
    public sealed class TextSplitTests : IDisposable
    {
        private const string Account = @"\d{3}-\d-\d{5}-\d";
        private readonly TempDir _dir = new();

        public void Dispose() => _dir.Dispose();

        private static int Run(params string[] tokens) =>
            CommandRunner.Execute(CommandCatalog.Find("split")!, Args.For("split", tokens));

        private static TextSplitSettings Settings(string pattern = Account, string strip = "", TextGroupMode mode = TextGroupMode.Change) =>
            new(TextRegion.Parse(TestPdfs.ValueRegion, 1f), TextSplitSettings.CompilePattern(pattern), strip, mode);

        private static string[] Groups(TextGrouping grouping) =>
            grouping.Groups.Select(g => $"{g.Value}:{g.StartPage}-{g.EndPage}").ToArray();

        // ------------------------------------------------------------------ grouping

        [Fact]
        public void Group_ValueOnFirstPageOnly_StartsFileAtEachValue()
        {
            // ตัวอย่างจากโจทย์: หน้า 1, 4, 6, 7 เจอเลขที่บัญชี
            var grouping = TextPageGrouper.Group(["A", null, null, "B", null, "C", "D"], TextGroupMode.Change);

            Assert.Equal(["A:1-3", "B:4-5", "C:6-6", "D:7-7"], Groups(grouping));
            Assert.Equal(4, grouping.MatchedPages);
            Assert.Equal(0, grouping.LeadingPagesSkipped);
        }

        [Fact]
        public void Group_ValueOnEveryPage_ChangeModeMergesSameValue()
        {
            var grouping = TextPageGrouper.Group(["A", "A", null, "B", "B", "C"], TextGroupMode.Change);

            Assert.Equal(["A:1-3", "B:4-5", "C:6-6"], Groups(grouping));
        }

        [Fact]
        public void Group_MatchMode_StartsFileOnEveryValue()
        {
            var grouping = TextPageGrouper.Group(["A", "A", null, "A"], TextGroupMode.Match);

            Assert.Equal(["A:1-1", "A:2-3", "A:4-4"], Groups(grouping));
        }

        [Fact]
        public void Group_CoverPagesBeforeFirstValue_AreSkipped()
        {
            var grouping = TextPageGrouper.Group([null, null, "A", null], TextGroupMode.Change);

            Assert.Equal(["A:3-4"], Groups(grouping));
            Assert.Equal(2, grouping.LeadingPagesSkipped);
        }

        [Fact]
        public void Group_NoValue_ReturnsNoGroups()
        {
            var grouping = TextPageGrouper.Group([null, null], TextGroupMode.Change);

            Assert.Empty(grouping.Groups);
            Assert.Equal(2, grouping.LeadingPagesSkipped);
        }

        // ------------------------------------------------------------------ value / options

        [Theory]
        [InlineData("A/C 111-2-12345-1 x", "", "111-2-12345-1")]
        [InlineData("A/C 111-2-12345-1 x", "-", "1112123451")]
        [InlineData("no account here", "-", null)]
        public void ExtractValue_PatternAndStrip_ReturnsExpected(string text, string strip, string? expected)
        {
            Assert.Equal(expected, Settings(strip: strip).ExtractValue(text));
        }

        [Fact]
        public void ExtractValue_NamedValueGroup_UsesGroupOnly()
        {
            var settings = Settings(pattern: @"No\.\s*(?<value>\d+)");

            Assert.Equal("4711", settings.ExtractValue("Account No. 4711 / page 1"));
        }

        [Fact]
        public void ExtractValue_OnlyStrippedCharacters_ReturnsNull()
        {
            Assert.Null(Settings(pattern: "-+", strip: "-").ExtractValue("---"));
        }

        [Fact]
        public void RegionParse_Millimetres_ConvertsToPoints()
        {
            var region = TextRegion.Parse("25.4, 0, 10, 5", 72f / 25.4f);

            Assert.Equal(72f, region.Left, 3);
            Assert.Equal(0f, region.Top, 3);
        }

        [Theory]
        [InlineData("1,2,3")]
        [InlineData("1,2,0,4")]
        [InlineData("-1,2,3,4")]
        [InlineData("a,2,3,4")]
        public void RegionParse_Invalid_Throws(string text)
        {
            Assert.Throws<ArgumentException>(() => TextRegion.Parse(text, 1f));
        }

        [Fact]
        public void ParseModeAndPattern_Invalid_Throw()
        {
            Assert.Throws<ArgumentException>(() => TextSplitSettings.ParseMode("sometimes"));
            Assert.Equal(TextGroupMode.Match, TextSplitSettings.ParseMode(" MATCH "));
            Assert.Throws<ArgumentException>(() => TextSplitSettings.CompilePattern("(unclosed"));
        }

        // ------------------------------------------------------------------ PDF

        [Fact]
        public void ReadValues_ReadsOnlyInsideRegion()
        {
            string pdf = TestPdfs.WithTextAt(_dir.File("in.pdf"), "111-2-12345-1", null, "222-3-45678-9");

            var values = SplitTextPlanner.ReadValues(pdf, 3, Settings(strip: "-"), 2, TestContext.Current.CancellationToken);

            Assert.Equal(["1112123451", null, "2223456789"], values);
        }

        [Fact]
        public void Split_ByText_CreatesFilesNamedByValue()
        {
            string pdf = TestPdfs.WithTextAt(_dir.File("in.pdf"),
                null, "111-2-12345-1", null, null, "222-3-45678-9", "222-3-45678-9", "333-4-56789-0");
            string output = _dir.File("out");
            string index = _dir.File("index.csv");

            Assert.Equal(ExitCodes.Success, Run("-i", pdf, "-o", output, "--split-by", "text",
                "--region", TestPdfs.ValueRegion, "--match", Account, "--strip", "-", "--export-index", index, "--threads", "2"));

            var files = Directory.GetFiles(output).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();
            Assert.Equal(["1112123451.pdf", "2223456789.pdf", "3334567890.pdf"], files);
            Assert.Equal(3, TestPdfs.PageCount(Path.Combine(output, "1112123451.pdf")));   // หน้า 2-4 (หน้า 1 = ปก)
            Assert.Equal(2, TestPdfs.PageCount(Path.Combine(output, "2223456789.pdf")));
            Assert.Contains("\"1112123451.pdf\",2,4", File.ReadAllText(index));
        }

        [Fact]
        public void Split_ByTextMatchMode_DuplicateValuesGetSuffix()
        {
            string pdf = TestPdfs.WithTextAt(_dir.File("in.pdf"), "111-2-12345-1", "111-2-12345-1");
            string output = _dir.File("out");

            Assert.Equal(ExitCodes.Success, Run("-i", pdf, "-o", output, "--split-by", "text",
                "--region", TestPdfs.ValueRegion, "--match", Account, "--group-on", "match"));

            var files = Directory.GetFiles(output).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();
            Assert.Equal(["111-2-12345-1.pdf", "111-2-12345-1_2.pdf"], files);
        }

        [Fact]
        public void Split_ByTextNoValue_ReturnsError()
        {
            string pdf = TestPdfs.WithTextAt(_dir.File("in.pdf"), null, null);

            Assert.Equal(ExitCodes.Error, Run("-i", pdf, "-o", _dir.File("out"), "--split-by", "text",
                "--region", TestPdfs.ValueRegion, "--match", Account));
        }

        [Theory]
        [InlineData("--region", "1,2,3,4")]
        [InlineData("--match", "x")]
        [InlineData("--split-by", "words")]
        public void Split_TextOptionsWithoutTextMode_ReturnsInvalidArguments(string option, string value)
        {
            string pdf = TestPdfs.WithTextAt(_dir.File("in.pdf"), "111-2-12345-1");

            Assert.Equal(ExitCodes.InvalidArguments, Run("-i", pdf, "-o", _dir.File("out"), option, value));
        }

        [Fact]
        public void Split_TextModeWithoutMatch_ReturnsInvalidArguments()
        {
            string pdf = TestPdfs.WithTextAt(_dir.File("in.pdf"), "111-2-12345-1");

            Assert.Equal(ExitCodes.InvalidArguments, Run("-i", pdf, "-o", _dir.File("out"), "--split-by", "text", "--region", TestPdfs.ValueRegion));
        }

        // ------------------------------------------------------------------ probe

        [Fact]
        public void Probe_ShowsLinesRegionTextAndValue()
        {
            string pdf = TestPdfs.WithTextAt(_dir.File("in.pdf"), "111-2-12345-1", null);

            var pages = SplitTextProbe.Run(pdf, "1-2", TextRegion.Parse(TestPdfs.ValueRegion, 1f), Settings(strip: "-"));

            Assert.Equal(2, pages.Count);
            var line = Assert.Single(pages[0].Lines, l => l.Text == "111-2-12345-1");
            Assert.InRange(line.Left, 399, 401);
            Assert.Equal("1112123451", pages[0].Value);
            Assert.Null(pages[1].Value);

            using var writer = new StringWriter();
            SplitTextProbe.Print(pages, 1f, "pt", writer);
            Assert.Contains("1112123451", writer.ToString());
        }

        [Fact]
        public void Probe_Command_ReturnsSuccessAndNeedsFile()
        {
            string pdf = TestPdfs.WithTextAt(_dir.File("in.pdf"), "111-2-12345-1");

            Assert.Equal(ExitCodes.Success, Run("-i", pdf, "--probe", "1", "--region", TestPdfs.ValueRegion, "--match", Account, "--units", "pt"));
            Assert.Equal(ExitCodes.InvalidArguments, Run("-i", _dir.Path, "--probe", "1"));
        }
    }
}
