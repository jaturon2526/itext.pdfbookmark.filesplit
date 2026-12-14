using System.Text.RegularExpressions;
using itext.pdfbookmark.filesplit.Pdf.Redaction;
using Rectangle = iText.Kernel.Geom.Rectangle;

namespace itext.pdfbookmark.filesplit.Tests
{
    public sealed class NormalizedTextMatcherTests
    {
        private const float CharWidth = 6f;
        private const float SpaceWidth = 4f;

        /// <summary>One glyph per char laid out left to right on the given baseline; ' ' only advances the pen.</summary>
        private static List<Glyph> Line(string text, float baseline, float x = 10f)
        {
            var glyphs = new List<Glyph>();
            foreach (char c in text)
            {
                if (c == ' ')
                {
                    x += CharWidth;
                    continue;
                }
                glyphs.Add(new Glyph(c.ToString(), new Rectangle(x, baseline - 3, CharWidth, 12), baseline, SpaceWidth));
                x += CharWidth;
            }
            return glyphs;
        }

        private static Regex Pattern(string pattern) => new(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));

        [Fact]
        public void Find_BrokenSaraAm_MatchesNormalizedWordAndCoversAllGlyphs()
        {
            var glyphs = Line("จํานวน", 700);

            var match = Assert.Single(NormalizedTextMatcher.Find(glyphs, Pattern("จำนวน")));

            Assert.Equal("จำนวน", match.Text);
            Assert.Equal(glyphs[0].Box.GetLeft(), match.Box.GetLeft(), 0.01f);
            Assert.Equal(glyphs[^1].Box.GetRight(), match.Box.GetRight(), 0.01f);
        }

        [Fact]
        public void Find_PuaToneMark_Matches()
        {
            // U+F70A = mai ek in legacy Thai fonts → "่"
            var glyphs = Line("ผูกู", 700);

            var match = Assert.Single(NormalizedTextMatcher.Find(glyphs, Pattern("ผู่กู่")));

            Assert.Equal(glyphs[0].Box.GetLeft(), match.Box.GetLeft(), 0.01f);
        }

        [Fact]
        public void Find_WordGap_InsertsSpace()
        {
            var glyphs = Line("CN 2026", 700);

            Assert.Single(NormalizedTextMatcher.Find(glyphs, Pattern(@"CN \d{4}")));
            Assert.Empty(NormalizedTextMatcher.Find(glyphs, Pattern(@"CN\d{4}")));
        }

        [Fact]
        public void Find_MatchAcrossLines_ReturnsOneBoxPerLine()
        {
            var glyphs = Line("AB", 700).Concat(Line("CD", 680)).ToList();

            var matches = NormalizedTextMatcher.Find(glyphs, Pattern(@"B\sC"));

            Assert.Equal(2, matches.Count);
            Assert.True(matches[0].Box.GetBottom() > matches[1].Box.GetTop() - 12);
            Assert.NotEqual(matches[0].Box.GetBottom(), matches[1].Box.GetBottom());
        }

        [Fact]
        public void Find_ContentOrderDiffersFromPosition_SortsLinesAndGlyphs()
        {
            // second line arrives first and glyphs are reversed: text must still read "user@example.com"
            var glyphs = Line("footer", 650).Concat(Line("user@example.com", 700)).Reverse().ToList();

            var match = Assert.Single(NormalizedTextMatcher.Find(glyphs, Pattern(@"[a-z]+@[a-z]+\.com")));

            Assert.Equal("user@example.com", match.Text);
        }

        [Fact]
        public void Find_NoGlyphsOrNoMatch_ReturnsEmpty()
        {
            Assert.Empty(NormalizedTextMatcher.Find([], Pattern("x")));
            Assert.Empty(NormalizedTextMatcher.Find(Line("abc", 700), Pattern("xyz")));
        }
    }
}
