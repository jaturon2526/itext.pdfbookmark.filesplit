using itext.pdfbookmark.filesplit.Pdf;

namespace itext.pdfbookmark.filesplit.Tests
{
    public class SplitFileNamesTests
    {
        [Fact]
        public void Next_DuplicatesGetNumberedSuffix()
        {
            var names = new SplitFileNames(4);

            Assert.Equal("A001.pdf", names.Next("A001", 1));
            Assert.Equal("a001_2.pdf", names.Next("a001", 2));   // ชนกับ A001 แบบไม่สนตัวพิมพ์ (NTFS)
            Assert.Equal("A001_3.pdf", names.Next("A001", 3));
            Assert.Equal(2, names.RenamedCount);
        }

        [Theory]
        [InlineData(@"D:\archive\B003", "B003.pdf")]
        [InlineData("x/y/report.pdf", "report.pdf")]
        [InlineData("CON", "_CON.pdf")]
        [InlineData("name. ", "name.pdf")]
        public void Next_SanitizesTitles(string title, string expected) =>
            Assert.Equal(expected, new SplitFileNames(1).Next(title, 1));

        [Fact]
        public void Next_ReplacesCharactersInvalidOnThisOs()
        {
            // ตัวอักษรต้องห้ามต่างกันตาม OS (Windows ห้าม : * ? " < > | ส่วน Linux ห้ามแค่ \0)
            string title = "a:b*c?d\"e<f>g|h";
            var invalid = Path.GetInvalidFileNameChars();
            string expected = new string(title.Select(c => invalid.Contains(c) ? '_' : c).ToArray()) + ".pdf";

            Assert.Equal(expected, new SplitFileNames(1).Next(title, 1));
        }

        [Theory]
        [InlineData("")]
        [InlineData("..")]
        [InlineData("   ")]
        public void Next_EmptyTitleFallsBackToIndex(string title) =>
            Assert.Equal("bookmark_0000007.pdf", new SplitFileNames(1).Next(title, 7));

        [Fact]
        public void Next_TruncatesVeryLongNames()
        {
            string name = new SplitFileNames(1).Next(new string('x', 500), 1);
            Assert.True(name.Length <= 204);
        }
    }
}
