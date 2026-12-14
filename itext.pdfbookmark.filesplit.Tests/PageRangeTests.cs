using itext.pdfbookmark.filesplit.Pdf;

namespace itext.pdfbookmark.filesplit.Tests
{
    public class PageRangeTests
    {
        private static readonly int[] ExpectedPages = { 2, 3, 4 };

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Parse_EmptyMeansAllPages(string? text) => Assert.Null(PageRange.Parse(text));

        [Theory]
        [InlineData("all")]
        [InlineData("ALL")]
        [InlineData("*")]
        [InlineData("")]
        [InlineData(null)]
        public void ParseOrAll_KeywordsMeanAllPages(string? text) => Assert.Null(PageRange.ParseOrAll(text));

        [Fact]
        public void Parse_ListsRangesAndOpenEnd()
        {
            var pages = PageRange.Parse("1-3, 5, 8-");

            Assert.True(PageRange.Contains(pages, 1));
            Assert.True(PageRange.Contains(pages, 3));
            Assert.False(PageRange.Contains(pages, 4));
            Assert.True(PageRange.Contains(pages, 5));
            Assert.False(PageRange.Contains(pages, 7));
            Assert.True(PageRange.Contains(pages, 8));
            Assert.True(PageRange.Contains(pages, 10_000));
        }

        [Fact]
        public void Contains_NullSetMeansEveryPage() => Assert.True(PageRange.Contains(null, 42));

        [Fact]
        public void Parse_ClampsToMaxPage()
        {
            var pages = PageRange.Parse("2-100", maxPage: 4)!;
            Assert.Equal(ExpectedPages, pages);
        }

        [Theory]
        [InlineData("5-2")]
        [InlineData("abc")]
        [InlineData("0")]
        [InlineData("-3")]
        public void Parse_InvalidThrows(string text) => Assert.Throws<ArgumentException>(() => PageRange.Parse(text));

        [Fact]
        public void Parse_HugeExplicitRangeIsRejectedInsteadOfExhaustingMemory()
        {
            var ex = Assert.Throws<ArgumentException>(() => PageRange.Parse("1-1500000000"));
            Assert.Contains("1-", ex.Message);
        }
    }
}
