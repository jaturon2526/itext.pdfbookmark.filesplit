using itext.pdfbookmark.filesplit.Pdf;
using itext.pdfbookmark.filesplit.Pdf.Extraction;

namespace itext.pdfbookmark.filesplit.Tests
{
    public sealed class TableReaderTests : IDisposable
    {
        private readonly TempDir _dir = new();

        public void Dispose() => _dir.Dispose();

        /// <summary>
        /// Page 1: header, rows 1 (Apple, wrapped "green" below) and 2, a Total line, a note under the table, and a
        /// second block on the right (row 3); page 2: row 4.
        /// </summary>
        private string Pdf() => TestPdfs.WithText(_dir.File("table.pdf"),
            (1, 45, 100, "No"), (1, 85, 100, "Item"), (1, 205, 100, "Amount"),
            (1, 45, 115, "1"), (1, 85, 115, "Apple"), (1, 205, 115, "10.00"),
            (1, 85, 130, "green"),
            (1, 45, 145, "2"), (1, 85, 145, "Pear"), (1, 205, 145, "20.00"),
            (1, 45, 160, "Total"), (1, 205, 160, "30.00"),
            (1, 85, 175, "(continued)"),
            (1, 305, 115, "3"), (1, 345, 115, "Plum tree"), (1, 465, 115, "5.00"),
            (2, 45, 115, "4"), (2, 85, 115, "Fig"), (2, 205, 115, "7.00"));

        private static ExtractTable Table(string lines) =>
            ExtractFieldFile.Parse(new StringReader(lines), "fields.txt", 1f).Tables[0];

        private static List<TableRow> Read(string pdf, ExtractTable table, int start = 1, int end = 2)
        {
            using var document = PdfDocuments.OpenRead(pdf);
            return new TableReader(document).Read(table, start, end);
        }

        private static string[] Text(List<TableRow> rows) => [.. rows.Select(r => string.Join("|", r.Cells.Select(c => c ?? "")))];

        [Fact]
        public void Read_KeyRegex_SkipsHeaderTotalAndNotes()
        {
            var table = Table("""
                table Items | 1-last:40,90,250,200 | No=40, Item=80, Amount=200 | No | ^\d+$
                """);

            var rows = Read(Pdf(), table);

            Assert.Equal(["1|Apple|10.00", "2|Pear|20.00", "4|Fig|7.00"], Text(rows));
            Assert.Equal([1, 1, 2], rows.Select(r => r.Page));
        }

        [Fact]
        public void Read_Wrap_AppendsLinesWithEmptyKeyToRowAbove()
        {
            var table = Table("""
                table Items | 1:40,90,250,200 | No=40, Item=80, Amount=200 | No wrap | ^\d+$
                """);

            Assert.Equal(["1|Apple green|10.00", "2|Pear|20.00"], Text(Read(Pdf(), table)));   // the note after Total is not attached
        }

        [Fact]
        public void Read_NoKeyRegex_AnyKeyTextStartsRow()
        {
            var table = Table("table Items | 1:40,90,250,80 | No=40, Item=80, Amount=200");

            Assert.Equal(["No|Item|Amount", "1|Apple|10.00", "2|Pear|20.00", "Total||30.00"], Text(Read(Pdf(), table)));
        }

        [Fact]
        public void Read_TwoBlocks_PageThenBlockOrder()
        {
            var table = Table("""
                table Items | *:40,90,250,200 | No=40, Item=80, Amount=200 | No | ^\d+$
                table Items | 1:300,90,250,200 | No=300, Item=340, Amount=460 | No | ^\d+$
                """);

            Assert.Equal(["1|Apple|10.00", "2|Pear|20.00", "3|Plum tree|5.00", "4|Fig|7.00"], Text(Read(Pdf(), table)));
        }

        [Fact]
        public void Read_PagesOutsideRecord_NoRows()
        {
            var table = Table("table Items | 3:40,90,250,200 | No=40, Item=80, Amount=200 | No | ^\\d+$");

            Assert.Empty(Read(Pdf(), table));
        }

        [Fact]
        public void Read_ThaiCell_Normalized()
        {
            string pdf = TestPdfs.WithThaiLines(_dir.File("thai.pdf"), "ยอดชําระ 100");
            var table = Table("table T | 1:40,90,500,20 | Text=40");

            Assert.Equal(["ยอดชำระ 100"], Text(Read(pdf, table, 1, 1)));
        }

        [Fact]
        public void Words_Region_ReturnsWordsWithLeftX()
        {
            using var document = PdfDocuments.OpenRead(Pdf());
            var reader = new TableReader(document);

            var lines = reader.Words(1, TextRegion.Parse("300,105,260,20", 1f));

            var line = Assert.Single(lines);
            Assert.Equal(115f, line.Top, 0.5f);
            Assert.Equal(["3", "Plum", "tree", "5.00"], line.Words.Select(w => w.Text));
            Assert.Equal(305f, line.Words[0].X, 0.5f);
            Assert.Equal(465f, line.Words[3].X, 0.5f);

            reader.Clear();
            Assert.Empty(reader.Words(2, TextRegion.Parse("300,105,260,20", 1f)));
        }
    }
}
