using itext.pdfbookmark.filesplit.Pdf;
using itext.pdfbookmark.filesplit.Pdf.Extraction;
using itext.pdfbookmark.filesplit.Pdf.Redaction;
using TextRegion = itext.pdfbookmark.filesplit.Pdf.TextRegion;

namespace itext.pdfbookmark.filesplit.Tests
{
    /// <summary>
    /// Every reader on a PDF whose marks are drawn past the start of the next consonant
    /// (<see cref="TestPdfs.WithReorderedThai"/>): before v1.7.1 they all gave "โทรศพทั์ ใบเสรจ็".
    /// </summary>
    public sealed class ThaiReadingOrderTests : IDisposable
    {
        private const string Expected = "โทรศัพท์ ใบเสร็จ";
        private readonly TempDir _dir = new();
        private readonly string _pdf;

        public ThaiReadingOrderTests()
        {
            _pdf = TestPdfs.WithReorderedThai(_dir.File("thai.pdf"), TestPdfs.ReorderedThaiParts);
        }

        public void Dispose() => _dir.Dispose();

        [Fact]
        public void SplitTextProbe_MarkAtNextBaseX_LineInReadingOrder()
        {
            var page = Assert.Single(SplitTextProbe.Run(_pdf, "1", null, null));

            Assert.Equal(Expected, Assert.Single(page.Lines).Text);
        }

        [Fact]
        public void RegionTextReader_MarkAtNextBaseX_ValueCorrect()
        {
            var page = Assert.Single(SplitTextProbe.Run(_pdf, "1", TextRegion.Parse("40,90,300,15", 1f), null));

            Assert.Equal(Expected, page.RegionText);
        }

        [Fact]
        public void Extract_FieldAndTable_MarkAtNextBaseX_ValuesCorrect()
        {
            var definition = ExtractFieldFile.Parse(new StringReader("""
                1:40,90,300,15 | Text
                table T | 1:40,90,300,15 | A=40, B=105
                """), "fields.txt", 1f);

            var record = Assert.Single(FieldExtractor.Run(new ExtractOptions { Input = _pdf, Definition = definition }, TestContext.Current.CancellationToken).Records);

            Assert.Equal(Expected, record.Values[0]);
            var row = Assert.Single(record.Tables[0]);
            Assert.Equal(["โทรศัพท์", "ใบเสร็จ"], row.Cells);   // marks stay in their consonant's column
        }

        [Fact]
        public void NormalizedTextMatcher_ReorderedMarks_ThaiWordFound()
        {
            using var document = PdfDocuments.OpenRead(_pdf);

            var matches = NormalizedRegexCleanupStrategy.FindOnPage(document.GetPage(1), new System.Text.RegularExpressions.Regex("ศัพท์|เสร็จ"));

            Assert.Equal(["ศัพท์", "เสร็จ"], matches.Select(m => m.Text));
        }

        [Fact]
        public void TableReader_Words_MarksNeverStartAWord()
        {
            using var document = PdfDocuments.OpenRead(_pdf);

            var line = Assert.Single(new TableReader(document).Words(1, TextRegion.Parse("40,90,300,15", 1f)));

            Assert.Equal(["โทรศัพท์", "ใบเสร็จ"], line.Words.Select(w => w.Text));
        }
    }
}
