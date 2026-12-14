using itext.pdfbookmark.filesplit.Pdf.Extraction;

namespace itext.pdfbookmark.filesplit.Tests
{
    public sealed class Pdf2DataProbePrinterTests
    {
        private static string Print(IReadOnlyList<Pdf2DataProbeItem> items, string pages = "1-3", float scale = 1f, string unit = "pt")
        {
            using var output = new StringWriter();
            Pdf2DataProbePrinter.Print(items, pages, scale, unit, output);
            return output.ToString();
        }

        private static Pdf2DataProbeItem Item(string field, int page, string text, string? message = null) =>
            new(field, page, 50, 100, 120, 14, text, message);

        [Fact]
        public void Print_BrokenThaiValue_ShowsNormalizedAndRaw()
        {
            string printed = Print([Item("amount_label", 1, "ชำาระคืน")]);

            Assert.Contains("amount_label [page 1] 50,100,120,14 pt | ชำระคืน", printed);
            Assert.Contains("ชำาระคืน", printed);
        }

        [Fact]
        public void Print_CleanValue_NoRawLine()
        {
            string printed = Print([Item("account", 1, "1234567890")]);

            Assert.Contains("| 1234567890", printed);
            Assert.DoesNotContain("raw", printed);
        }

        [Fact]
        public void Print_PageFilter_SkipsOtherPages()
        {
            string printed = Print([Item("name", 1, "first"), Item("name", 5, "fifth")], pages: "5");

            Assert.Contains("fifth", printed);
            Assert.DoesNotContain("first", printed);
        }

        [Theory]
        [InlineData("all")]
        [InlineData("ALL")]
        [InlineData("*")]
        public void Print_AllPages_ShowsEveryPage(string pages)
        {
            string printed = Print([Item("name", 1, "first"), Item("name", 5, "fifth")], pages: pages);

            Assert.Contains("first", printed);
            Assert.Contains("fifth", printed);
        }

        [Fact]
        public void Print_MissingField_ShowsNotFoundWithMessage()
        {
            string printed = Print([new Pdf2DataProbeItem("due_date", 0, 0, 0, 0, 0, "", "Data field is not found")]);

            Assert.Contains("due_date : (not found) Data field is not found", printed);
        }

        [Fact]
        public void Print_WarningMessageAndUnits_ShowsBoth()
        {
            string printed = Print([Item("total", 2, "100.00", "value looks wrong")], scale: 72f / 25.4f, unit: "mm");

            Assert.Contains("total [page 2] 17.6,35.3,42.3,4.9 mm | 100.00", printed);
            Assert.Contains("! value looks wrong", printed);
        }

        [Fact]
        public void Print_LongValue_Truncated()
        {
            string printed = Print([Item("table", 1, new string('x', 500))]);

            Assert.Contains(new string('x', Pdf2DataProbePrinter.MaxValueLength) + "…", printed);
            Assert.DoesNotContain(new string('x', Pdf2DataProbePrinter.MaxValueLength + 1), printed);
        }

        [Fact]
        public void Print_NoItems_SaysTemplateHasNoFields()
        {
            Assert.Contains("no data fields", Print([]));
        }
    }
}
