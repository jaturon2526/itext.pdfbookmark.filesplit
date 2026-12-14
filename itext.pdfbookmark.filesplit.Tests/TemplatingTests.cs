using itext.pdfbookmark.filesplit.Pdf.Templating;

namespace itext.pdfbookmark.filesplit.Tests
{
    public class CsvParserTests
    {
        private static readonly string[] ExpectedQuotedFields = { "1", "12 \"Main\" St,\nBangkok" };
        private static readonly string[] ExpectedFirstRow = { "a", "b" };
        private static readonly string[] ExpectedSecondRow = { "c", "d" };
        private static readonly string[] ExpectedEmptyFields = { "", "x", "" };

        private static List<List<string>> Parse(string text, char delimiter = ',') =>
            CsvParser.ReadRows(new StringReader(text), delimiter).ToList();

        [Fact]
        public void ReadRows_QuotedFieldsWithDelimiterNewLineAndEscapedQuotes()
        {
            var rows = Parse("id,address\r\n1,\"12 \"\"Main\"\" St,\nBangkok\"\n");

            Assert.Equal(2, rows.Count);
            Assert.Equal(ExpectedQuotedFields, rows[1]);
        }

        [Fact]
        public void ReadRows_SkipsBlankLinesAndKeepsLastLineWithoutNewLine()
        {
            var rows = Parse("a|b\n\n\nc|d", '|');
            Assert.Equal(2, rows.Count);
            Assert.Equal(ExpectedFirstRow, rows[0]);
            Assert.Equal(ExpectedSecondRow, rows[1]);
        }

        [Fact]
        public void ReadRows_EmptyFieldsArePreserved() =>
            Assert.Equal(ExpectedEmptyFields, Parse(",x,\n")[0]);
    }

    public class ValueConverterTests
    {
        private static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Amount"] = "decimal", ["Qty"] = "int", ["Date"] = "date", ["Active"] = "bool", ["Code"] = "string",
        };

        [Fact]
        public void FromText_ConvertsDeclaredColumnsOnly()
        {
            Assert.Equal(1234.5m, ValueConverter.FromText("1,234.50", "Amount", Types));
            Assert.Equal(12L, ValueConverter.FromText(" 12 ", "qty", Types));
            Assert.Equal(new DateTime(2026, 9, 30), ValueConverter.FromText("30/09/2026", "Date", Types));
            Assert.Equal(new DateTime(2026, 9, 30), ValueConverter.FromText("2026-09-30", "Date", Types));
            Assert.True(Assert.IsType<bool>(ValueConverter.FromText("Yes", "Active", Types)));
            Assert.False(Assert.IsType<bool>(ValueConverter.FromText("0", "Active", Types)));
            Assert.Equal("00123", ValueConverter.FromText("00123", "Undeclared", Types));
        }

        [Fact]
        public void FromText_UnparseableValuesStayAsText()
        {
            Assert.Equal("n/a", ValueConverter.FromText("n/a", "Amount", Types));
            Assert.Equal("someday", ValueConverter.FromText("someday", "Date", Types));
            Assert.Equal("maybe", ValueConverter.FromText("maybe", "Active", Types));
            Assert.Null(ValueConverter.FromText("  ", "Amount", Types));
        }

        [Fact]
        public void Normalize_ExcelDoubles()
        {
            Assert.Equal(12.5m, ValueConverter.Normalize(12.5d, "Amount", Types));
            Assert.Equal(3L, ValueConverter.Normalize(3.0d, "Qty", Types));
            Assert.Equal("123", ValueConverter.Normalize(123d, "Code", Types));
            Assert.Equal(7d, ValueConverter.Normalize(7d, "Other", Types));
        }

        [Theory]
        [InlineData(12345d, "12345")]
        [InlineData(1.5d, "1.5")]
        [InlineData(null, "")]
        [InlineData(" A01 ", "A01")]
        public void KeyString_IsCultureInvariantAndDropsIntegerDecimals(object? value, string expected) =>
            Assert.Equal(expected, ValueConverter.KeyString(value));

        [Fact]
        public void ToDecimal_HandlesCommonTypes()
        {
            Assert.Equal(0m, ValueConverter.ToDecimal(null));
            Assert.Equal(5m, ValueConverter.ToDecimal(5L));
            Assert.Equal(5m, ValueConverter.ToDecimal(5));
            Assert.Equal(2.5m, ValueConverter.ToDecimal(2.5d));
            Assert.Equal(1000m, ValueConverter.ToDecimal("1,000"));
            Assert.Equal(0m, ValueConverter.ToDecimal("x"));
        }

        [Fact]
        public void IsEmptyList_Variants()
        {
            Assert.True(ValueConverter.IsEmptyList(null));
            Assert.True(ValueConverter.IsEmptyList(new List<int>()));
            Assert.False(ValueConverter.IsEmptyList(new List<int> { 1 }));
            Assert.False(ValueConverter.IsEmptyList("text"));
            Assert.True(ValueConverter.IsEmptyList(LazyEmpty()));

            // Lazy iterator (not an ICollection) so the enumeration path is exercised
            static IEnumerable<int> LazyEmpty() { yield break; }
        }
    }

    public class PagingBuilderTests
    {
        private static DataRecord Row(decimal amount) => new() { ["Amount"] = amount };

        [Fact]
        public void Build_SplitsRowsAndCarriesTotals()
        {
            var record = new DataRecord
            {
                ["Opening"] = 100m,
                ["Items"] = new List<DataRecord> { Row(10), Row(20), Row(30), Row(40), Row(50) },
            };
            var paging = new PagingSettings
            {
                Items = "Items", RowsPerPage = 2, FirstPageRows = 1,
                SumFields = ["Amount"],
                Opening = new(StringComparer.OrdinalIgnoreCase) { ["Amount"] = "Opening" },
            };

            var (pages, grand) = PagingBuilder.Build(record, paging);

            Assert.Equal(3, pages.Count);                                   // 1 + 2 + 2
            Assert.Equal(100m, ((DataRecord)pages[0]["carry_in"]!)["Amount"]);
            Assert.Equal(110m, ((DataRecord)pages[0]["carry_out"]!)["Amount"]);
            Assert.Equal(50m, ((DataRecord)pages[1]["page_total"]!)["Amount"]);
            Assert.Equal(250m, grand["Amount"]);
            Assert.True(Assert.IsType<bool>(pages[0]["is_first"]));
            Assert.True(Assert.IsType<bool>(pages[2]["is_last"]));
            Assert.Equal(3, pages[1]["count"]);

            var lastRow = (DataRecord)((List<object?>)pages[2]["rows"]!)[1]!;
            Assert.Equal(250m, ((DataRecord)lastRow["_running"]!)["Amount"]);
        }

        [Fact]
        public void Build_NoItemsStillProducesOnePage()
        {
            var (pages, grand) = PagingBuilder.Build(new DataRecord(), new PagingSettings { Items = "Missing", SumFields = ["Amount"] });

            Assert.Single(pages);
            Assert.Equal(0m, grand["Amount"]);
        }
    }
}
