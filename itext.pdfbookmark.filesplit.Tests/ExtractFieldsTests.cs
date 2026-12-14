using itext.pdfbookmark.filesplit.Pdf.Extraction;

namespace itext.pdfbookmark.filesplit.Tests
{
    public sealed class ExtractFieldsTests
    {
        private static ExtractDefinition Parse(string text, float scale = 1f) =>
            ExtractFieldFile.Parse(new StringReader(text), "fields.txt", scale);

        [Fact]
        public void Parse_ValidLines_ReturnsFieldsInOrder()
        {
            var fields = Parse("""
                # comment
                1:35,82,230,18 | FullName | ^เรียน\s+(?<value>.+)

                  2 : 10.5,20,30,40|Address1
                1:1,2,3,4 | Choice | A|B
                """).Fields;

            Assert.Equal(["FullName", "Address1", "Choice"], fields.Select(f => f.Name));
            Assert.Equal("2", fields[1].Pages.ToString());
            Assert.Equal(10.5f, fields[1].Region.Left);
            Assert.Null(fields[1].Pattern);
            Assert.Equal("A|B", fields[2].Pattern!.ToString());   // everything after the 2nd | is the regex
        }

        [Fact]
        public void Parse_SameNameTwice_IsFallbackLineWithOneColumn()
        {
            var definition = Parse("""
                1:1,2,3,4 | Acct | \d+
                2:5,6,7,8 | ACCT | \d+
                1:1,2,3,4 | Name
                """);

            Assert.Equal(3, definition.Fields.Count);
            Assert.Equal(["Acct", "Name"], definition.FieldNames);
            Assert.Equal([0, 0, 1], definition.FieldIndex);
        }

        [Fact]
        public void Parse_TableLines_BlocksShareColumns()
        {
            var definition = Parse("""
                1:1,2,3,4 | Name
                table Items | 1:40,90,250,200 | No=40, Item=80, Amount=200 | No | ^\d+$
                table items | 2-last:300,90,250,200 | No=300, Item=340, Amount=460 | No wrap
                table Notes | *:10,10,100,100 | Text=10
                """);

            Assert.Equal(["Name"], definition.FieldNames);
            Assert.Equal(2, definition.Tables.Count);
            var items = definition.Tables[0];
            Assert.Equal(["No", "Item", "Amount"], items.Columns);
            Assert.Equal(2, items.Blocks.Count);
            Assert.Equal([300f, 340f, 460f], items.Blocks[1].ColumnX);
            Assert.False(items.Blocks[0].Wrap);
            Assert.True(items.Blocks[1].Wrap);
            Assert.Null(items.Blocks[1].Key);
            Assert.Equal("2-last", items.Blocks[1].Pages.ToString());
            Assert.Equal(0, definition.Tables[1].Blocks[0].KeyColumn);
        }

        [Fact]
        public void Parse_TableOnly_IsValid()
        {
            var definition = Parse("table T | 1:10,10,100,100 | A=10, B=50 | B");

            Assert.Empty(definition.Fields);
            Assert.Equal(1, Assert.Single(definition.Tables).Blocks[0].KeyColumn);
        }

        [Fact]
        public void Parse_Units_ScalesRegionAndColumns()
        {
            var definition = Parse("1:10,20,30,40 | Name\ntable T | 1:10,10,100,100 | A=10, B=50", 72f / 25.4f);

            Assert.Equal(28.35f, definition.Fields[0].Region.Left, 0.01f);
            Assert.Equal(113.39f, definition.Fields[0].Region.Height, 0.01f);
            Assert.Equal(141.73f, definition.Tables[0].Blocks[0].ColumnX[1], 0.01f);
        }

        [Theory]
        [InlineData("1:1,2,3,4 | file", "line 1")]                                            // reserved column
        [InlineData("x\n1:1,2,3 | A", "line 1")]                                              // no |
        [InlineData("1:1,2,3,4 | A\n1:1,2,3 | B", "line 2")]                                  // bad region
        [InlineData("0:1,2,3,4 | A", "line 1")]                                               // page < 1
        [InlineData("p:1,2,3,4 | A", "line 1")]                                               // page not a number
        [InlineData("1,2,3,4 | A", "line 1")]                                                 // no page
        [InlineData("1:1,2,3,4 |   ", "line 1")]                                              // no name
        [InlineData("# c\n1:1,2,3,4 | A | (unclosed", "line 2")]                              // bad regex
        [InlineData("table T | 1:10,10,100,100", "line 1")]                                   // no columns
        [InlineData("table  | 1:10,10,100,100 | A=10", "line 1")]                             // no name
        [InlineData("table A/B | 1:10,10,100,100 | A=10", "line 1")]                          // bad sheet name
        [InlineData("table Records | 1:10,10,100,100 | A=10", "line 1")]                      // main sheet name
        [InlineData("table T | 1:10,10,100,100 | A=50, B=20", "line 1")]                      // columns not ascending
        [InlineData("table T | 1:10,10,100,100 | A=5", "line 1")]                             // column left of the box
        [InlineData("table T | 1:10,10,100,100 | A=10, B=200", "line 1")]                     // column right of the box
        [InlineData("table T | 1:10,10,100,100 | A=10, a=20", "line 1")]                      // duplicate column
        [InlineData("table T | 1:10,10,100,100 | A=10, page=20", "line 1")]                   // reserved column
        [InlineData("table T | 1:10,10,100,100 | A, B=20", "line 1")]                         // column without x
        [InlineData("table T | 1:10,10,100,100 | A=x", "line 1")]                             // x not a number
        [InlineData("table T | 1:10,10,100,100 | A=10 | Nope", "line 1")]                     // unknown key column
        [InlineData("table T | 1:10,10,100,100 | A=10\ntable T | 1:10,10,100,100 | B=10", "line 2")]  // other columns
        [InlineData("1:1,2,3,4 | T\ntable T | 1:10,10,100,100 | A=10", "line 2")]             // table named like a field
        [InlineData("table T | 1:10,10,100,100 | A=10\n1:1,2,3,4 | t", "line 2")]             // field named like a table
        [InlineData("table end_page | 1:10,10,100,100 | A=10", "line 1")]                     // reserved table name
        public void Parse_BadLine_ThrowsWithLineNumber(string text, string expected)
        {
            var ex = Assert.Throws<ArgumentException>(() => Parse(text));

            Assert.Contains("fields.txt", ex.Message);
            Assert.Contains(expected, ex.Message);
        }

        [Fact]
        public void Parse_OnlyComments_Throws()
        {
            Assert.Throws<ArgumentException>(() => Parse("# nothing\n\n"));
        }

        [Fact]
        public void Load_MissingFile_ThrowsFileNotFound()
        {
            using var dir = new TempDir();

            Assert.Throws<FileNotFoundException>(() => ExtractFieldFile.Load(dir.File("missing.txt"), 1f));
        }

        [Fact]
        public void Load_Utf8File_ReadsThaiRegex()
        {
            using var dir = new TempDir();
            string path = dir.File("fields.txt");
            File.WriteAllText(path, "1:1,2,3,4 | Name | ^เรียน\\s+(?<value>.+)\n", new System.Text.UTF8Encoding(true));

            var field = Assert.Single(ExtractFieldFile.Load(path, 1f).Fields);

            Assert.Equal("สมชาย ใจดี", field.Value("เรียน   สมชาย\nใจดี"));
        }

        [Theory]
        [InlineData(null, null)]
        [InlineData("   ", null)]
        [InlineData("  a \n b\t c  ", "a b c")]
        public void Value_NoPattern_CollapsesWhitespace(string? text, string? expected)
        {
            var field = Assert.Single(Parse("1:1,2,3,4 | A").Fields);

            Assert.Equal(expected, field.Value(text));
        }

        [Theory]
        [InlineData("acct 111-2-33333-4 x", "111-2-33333-4")]
        [InlineData("acct 1112333334", "1112333334")]
        [InlineData("no number", null)]
        public void Value_Pattern_ReturnsFirstMatch(string text, string? expected)
        {
            var field = Assert.Single(Parse(@"1:1,2,3,4 | Acct | \d{3}-?\d-?\d{5}-?\d").Fields);

            Assert.Equal(expected, field.Value(text));
        }

        [Fact]
        public void Value_EmptyValueGroup_ReturnsNull()
        {
            var field = Assert.Single(Parse(@"1:1,2,3,4 | A | x(?<value>\s*)").Fields);

            Assert.Null(field.Value("x"));
        }
    }
}
