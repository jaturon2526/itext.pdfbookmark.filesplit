using System.Text.Json;
using itext.pdfbookmark.filesplit.Pdf.Extraction;
using Rectangle = iText.Kernel.Geom.Rectangle;

namespace itext.pdfbookmark.filesplit.Tests
{
    public sealed class Pdf2DataJsonTests
    {
        private static Pdf2DataDocument Sample() => new(
            "inv001.pdf", "invoice-template.pdf", 2, 1, 1,
            [
                new Pdf2DataField("amount_label", null, [new Pdf2DataElement(1, 50.123f, 700, 61.4f, 14, Pdf2DataElement.TextType, "ชำาระคืน <x>", null)]),
                new Pdf2DataField("due_date", "Data field is not found", []),
                new Pdf2DataField("items", null, [new Pdf2DataElement(2, 40, 300, 500, 80, Pdf2DataElement.TableType, null, [["A", "1"], ["B", "2"]])]),
                new Pdf2DataField("logo", null, [new Pdf2DataElement(1, 10, 800, 30, 30, Pdf2DataElement.ImageType, null, null)]),
            ]);

        [Fact]
        public void Serialize_Document_WritesStatisticsFieldsAndRawValues()
        {
            using var json = JsonDocument.Parse(Pdf2DataJson.Serialize(Sample()));
            var root = json.RootElement;

            Assert.Equal("inv001.pdf", root.GetProperty("file").GetString());
            Assert.Equal(2, root.GetProperty("statistics").GetProperty("correct").GetInt32());
            Assert.Equal(1, root.GetProperty("statistics").GetProperty("errors").GetInt32());

            var amount = root.GetProperty("fields").GetProperty("amount_label");
            Assert.Equal(JsonValueKind.Null, amount.GetProperty("message").ValueKind);
            var value = amount.GetProperty("values")[0];
            Assert.Equal("text", value.GetProperty("type").GetString());
            Assert.Equal("ชำาระคืน <x>", value.GetProperty("value").GetString());   // raw value, not normalized
            Assert.Equal(50.12, value.GetProperty("bbox").GetProperty("x").GetDouble(), 2);
            Assert.Equal(1, value.GetProperty("page").GetInt32());
        }

        [Fact]
        public void Serialize_MissingTableAndImage_WritesExpectedShapes()
        {
            var fields = JsonDocument.Parse(Pdf2DataJson.Serialize(Sample())).RootElement.GetProperty("fields");

            var due = fields.GetProperty("due_date");
            Assert.Equal("Data field is not found", due.GetProperty("message").GetString());
            Assert.Equal(0, due.GetProperty("values").GetArrayLength());

            var rows = fields.GetProperty("items").GetProperty("values")[0].GetProperty("rows");
            Assert.Equal("B", rows[1][0].GetString());

            var logo = fields.GetProperty("logo").GetProperty("values")[0];
            Assert.Equal("image", logo.GetProperty("type").GetString());
            Assert.False(logo.TryGetProperty("value", out _));
        }

        [Fact]
        public void Serialize_ThaiText_NotEscaped()
        {
            string text = Pdf2DataJson.Serialize(Sample());

            Assert.Contains("ชำาระคืน", text);
            Assert.DoesNotContain("<x>", text);   // HTML-sensitive chars stay escaped
        }

        [Fact]
        public void Write_File_RoundTrips()
        {
            using var dir = new TempDir();
            string path = dir.File("out.json");

            Pdf2DataJson.Write(path, Sample());

            Assert.Equal(Pdf2DataJson.Serialize(Sample()), File.ReadAllText(path));
        }

        [Fact]
        public void DisplayText_TableAndImage_Flattened()
        {
            var table = Sample().Fields[2].Elements[0];
            var image = Sample().Fields[3].Elements[0];

            Assert.Equal("A | 1 / B | 2", table.DisplayText);
            Assert.Equal("(image)", image.DisplayText);
        }

        [Fact]
        public void ToItems_PdfBoxes_ConvertedToTopLeftOfCropBox()
        {
            var items = Pdf2DataProbePrinter.ToItems(Sample().Fields, page => page == 1 ? new Rectangle(0, 0, 595, 842) : null);

            var amount = Assert.Single(items, i => i.Field == "amount_label");
            Assert.Equal(50.123f, amount.Left, 0.01f);
            Assert.Equal(842 - (700 + 14), amount.Top, 0.01f);

            var due = Assert.Single(items, i => i.Field == "due_date");
            Assert.Equal(0, due.Page);
            Assert.Equal("Data field is not found", due.Message);

            var table = Assert.Single(items, i => i.Field == "items");   // page 2: no crop box known
            Assert.Equal(0, table.Top);
        }
    }
}
