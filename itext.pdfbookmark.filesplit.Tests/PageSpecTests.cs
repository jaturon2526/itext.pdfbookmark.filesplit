using itext.pdfbookmark.filesplit.Pdf.Extraction;

namespace itext.pdfbookmark.filesplit.Tests
{
    public sealed class PageSpecTests
    {
        /// <summary>Record on pages 11..15 (5 pages).</summary>
        [Theory]
        [InlineData("1", new[] { 11 })]
        [InlineData("3", new[] { 13 })]
        [InlineData("last", new[] { 15 })]
        [InlineData("LAST-1", new[] { 14 })]
        [InlineData("2-3", new[] { 12, 13 })]
        [InlineData("2-last", new[] { 12, 13, 14, 15 })]
        [InlineData("4-", new[] { 14, 15 })]
        [InlineData("*", new[] { 11, 12, 13, 14, 15 })]
        [InlineData("last-2-last", new[] { 13, 14, 15 })]
        [InlineData("3-last-1", new[] { 13, 14 })]
        [InlineData("9", new int[0])]               // past the record
        [InlineData("4-9", new[] { 14, 15 })]       // clipped to the record
        [InlineData("last-9", new int[0])]          // before the record
        [InlineData("5-last-3", new int[0])]        // start after end for this record length
        public void Resolve_Spec_ReturnsPagesInsideRecord(string spec, int[] expected)
        {
            Assert.Equal(expected, PageSpec.Parse(spec).Resolve(11, 15));
        }

        [Theory]
        [InlineData("")]
        [InlineData("0")]
        [InlineData("-1")]
        [InlineData("last-x")]
        [InlineData("lastx")]
        [InlineData("5-2")]
        [InlineData("last-1-last-3")]
        [InlineData("1-2-3")]
        [InlineData("99999999999")]
        public void Parse_Invalid_Throws(string spec)
        {
            Assert.Throws<ArgumentException>(() => PageSpec.Parse(spec));
        }

        [Theory]
        [InlineData("1", true)]
        [InlineData("1-1", true)]
        [InlineData("1-2", false)]
        [InlineData("last", false)]
        [InlineData("*", false)]
        public void IsFirstPageOnly_Spec_Expected(string spec, bool expected)
        {
            Assert.Equal(expected, PageSpec.Parse(spec).IsFirstPageOnly);
        }

        [Theory]
        [InlineData("1", "1")]
        [InlineData("2-", "2-last")]
        [InlineData("*", "1-last")]
        [InlineData("last-2", "last-2")]
        public void ToString_Spec_Normalized(string spec, string expected)
        {
            Assert.Equal(expected, PageSpec.Parse(spec).ToString());
        }
    }
}
