using System.Text;
using System.Text.Json;
using itext.pdfbookmark.filesplit.Pdf.Extraction;
using MiniExcelLibs;

namespace itext.pdfbookmark.filesplit.Tests
{
    public sealed class ExtractWritersTests : IDisposable
    {
        private readonly TempDir _dir = new();

        public void Dispose() => _dir.Dispose();

        private static readonly ExtractDefinition Definition = ExtractFieldFile.Parse(new StringReader("""
            1:1,2,3,4 | Name
            1:1,2,3,4 | Amount
            table Items | 1:10,10,100,100 | No=10, Item=50
            """), "fields.txt", 1f);

        private static readonly ExtractDefinition NoTables = ExtractFieldFile.Parse(new StringReader("1:1,2,3,4 | Name\n1:1,2,3,4 | Amount"), "f.txt", 1f);

        private static List<ExtractRecord> Records() =>
        [
            new(@"D:\in\a.pdf", 1, 1, 6, ["ชำระคืน, \"ด่วน\"", "=1+1"])
            {
                Tables = [[new TableRow(1, ["1", "แอปเปิ้ล"]), new TableRow(2, ["2", null])]],
            },
            new(@"D:\in\a.pdf", 2, 7, 12, [null, "-12.50"]) { Tables = [[]] },
        ];

        [Theory]
        [InlineData("json", new[] { ExtractFormat.Json })]
        [InlineData("csv, XLSX ,csv", new[] { ExtractFormat.Csv, ExtractFormat.Xlsx })]
        [InlineData("excel;text tsv", new[] { ExtractFormat.Xlsx, ExtractFormat.Txt })]
        public void ParseFormats_ValidList_ReturnsDistinctFormats(string text, ExtractFormat[] expected)
        {
            Assert.Equal(expected, ExtractWriters.ParseFormats(text));
        }

        [Theory]
        [InlineData("pdf")]
        [InlineData(" , ")]
        public void ParseFormats_Invalid_Throws(string text)
        {
            Assert.Throws<ArgumentException>(() => ExtractWriters.ParseFormats(text));
        }

        [Fact]
        public void ResolveOutputs_ExtensionFormatAndFolder_ReturnsPaths()
        {
            Assert.Equal([(ExtractFormat.Xlsx, @"D:\out\r.xlsx")], ExtractWriters.ResolveOutputs(@"D:\out\r.xlsx", null));
            Assert.Equal([(ExtractFormat.Csv, @"D:\out\r.csv"), (ExtractFormat.Json, @"D:\out\r.json")],
                ExtractWriters.ResolveOutputs(@"D:\out\r.xlsx", "csv,json"));
            Assert.Equal([(ExtractFormat.Txt, @"D:\out\r.txt")], ExtractWriters.ResolveOutputs(@"D:\out\r", "txt"));
            Assert.Equal([(ExtractFormat.Json, @"D:\out\extract.json")], ExtractWriters.ResolveOutputs(@"D:\out\", "json"));
        }

        [Theory]
        [InlineData(@"D:\out\r")]
        [InlineData(@"D:\out\r.pdf")]
        public void ResolveOutputs_UnknownExtensionWithoutFormat_Throws(string output)
        {
            Assert.Throws<ArgumentException>(() => ExtractWriters.ResolveOutputs(output, null));
        }

        [Fact]
        public void ChildPath_TableName_InsertedBeforeExtension()
        {
            Assert.Equal(@"D:\out\r.Items.csv", ExtractWriters.ChildPath(@"D:\out\r.csv", "Items"));
        }

        [Fact]
        public void Write_Json_FlatObjectsWithThaiNullsAndNestedTables()
        {
            string path = _dir.File("r.json");

            Assert.Equal([path], ExtractWriters.Write(path, ExtractFormat.Json, Definition, Records()));

            string text = File.ReadAllText(path);
            Assert.Contains("ชำระคืน", text);   // not \u-escaped
            using var json = JsonDocument.Parse(text);
            var first = json.RootElement[0];
            Assert.Equal("a.pdf", first.GetProperty("file").GetString());
            Assert.Equal(6, first.GetProperty("end_page").GetInt32());
            Assert.Equal("=1+1", first.GetProperty("Amount").GetString());   // JSON keeps the raw value
            var items = first.GetProperty("Items");
            Assert.Equal(2, items.GetArrayLength());
            Assert.Equal("แอปเปิ้ล", items[0].GetProperty("Item").GetString());
            Assert.Equal(2, items[1].GetProperty("page").GetInt32());
            Assert.Equal(2, items[1].GetProperty("row").GetInt32());
            Assert.Equal(JsonValueKind.Null, items[1].GetProperty("Item").ValueKind);
            Assert.Equal(JsonValueKind.Null, json.RootElement[1].GetProperty("Name").ValueKind);
            Assert.Equal(0, json.RootElement[1].GetProperty("Items").GetArrayLength());
        }

        [Fact]
        public void Write_Csv_BomQuotingFormulaGuardAndChildFile()
        {
            string path = _dir.File("r.csv");

            var written = ExtractWriters.Write(path, ExtractFormat.Csv, Definition, Records());

            Assert.Equal([path, _dir.File("r.Items.csv")], written);
            byte[] bytes = File.ReadAllBytes(path);
            Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
            var lines = File.ReadAllLines(path, Encoding.UTF8);
            Assert.Equal("file,record,start_page,end_page,Name,Amount", lines[0]);
            Assert.Equal("a.pdf,1,1,6,\"ชำระคืน, \"\"ด่วน\"\"\",'=1+1", lines[1]);
            Assert.Equal("a.pdf,2,7,12,,-12.50", lines[2]);   // negative number is not a formula

            var child = File.ReadAllLines(_dir.File("r.Items.csv"), Encoding.UTF8);
            Assert.Equal(["file,record,page,row,No,Item", "a.pdf,1,1,1,1,แอปเปิ้ล", "a.pdf,1,2,2,2,"], child);
        }

        [Fact]
        public void Write_Txt_TabSeparatedWithoutTables()
        {
            string path = _dir.File("r.txt");

            Assert.Equal([path], ExtractWriters.Write(path, ExtractFormat.Txt, NoTables, Records()));

            var lines = File.ReadAllLines(path, Encoding.UTF8);
            Assert.Equal("file\trecord\tstart_page\tend_page\tName\tAmount", lines[0]);
            Assert.Equal("a.pdf\t1\t1\t6\tชำระคืน, \"ด่วน\"\t'=1+1", lines[1]);
        }

        [Fact]
        public void Write_Xlsx_MainAndTableSheets()
        {
            string path = _dir.File("r.xlsx");

            ExtractWriters.Write(path, ExtractFormat.Xlsx, Definition, Records());

            Assert.Equal(["Records", "Items"], MiniExcel.GetSheetNames(path));
            var rows = MiniExcel.Query(path, useHeaderRow: true, sheetName: "Records").Cast<IDictionary<string, object?>>().ToList();
            Assert.Equal(2, rows.Count);
            Assert.Equal("ชำระคืน, \"ด่วน\"", rows[0]["Name"]?.ToString());
            Assert.Equal("=1+1", rows[0]["Amount"]?.ToString());   // stored as text, not a formula
            Assert.Equal("7", rows[1]["start_page"]?.ToString());
            var items = MiniExcel.Query(path, useHeaderRow: true, sheetName: "Items").Cast<IDictionary<string, object?>>().ToList();
            Assert.Equal("แอปเปิ้ล", items[0]["Item"]?.ToString());
            Assert.Empty(Directory.GetFiles(_dir.Path, "*.tmp-*"));
        }

        [Fact]
        public void Write_XlsxNoRecords_HeadersOnly()
        {
            string path = _dir.File("empty.xlsx");

            ExtractWriters.Write(path, ExtractFormat.Xlsx, Definition, []);

            var header = MiniExcel.Query(path, sheetName: "Items").Cast<IDictionary<string, object?>>().First();
            Assert.Contains("Item", header.Values.Select(v => v?.ToString()));
        }

        [Fact]
        public void Write_ExistingFile_Overwritten()
        {
            string path = _dir.File("r.csv");
            File.WriteAllText(path, "old");

            ExtractWriters.Write(path, ExtractFormat.Csv, NoTables, Records());

            Assert.StartsWith("file,", File.ReadAllLines(path, Encoding.UTF8)[0]);
        }

        [Theory]
        [InlineData("+1", "'+1")]
        [InlineData("@x", "'@x")]
        [InlineData("-abc", "'-abc")]
        [InlineData("-5", "-5")]
        [InlineData("abc", "abc")]
        public void NeutralizeFormula_RiskyStart_Prefixed(string value, string expected)
        {
            Assert.Equal(expected, ExtractWriters.NeutralizeFormula(value));
        }
    }
}
