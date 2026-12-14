using System.Text;
using itext.pdfbookmark.filesplit.Pdf;

namespace itext.pdfbookmark.filesplit.Tests
{
    /// <summary>Pieces mimic the real PDFs: zero-width marks drawn at the right edge of their consonant, in content order.</summary>
    public sealed class ThaiLineBuilderTests
    {
        private const float Base = 700;

        /// <summary>A glyph: text from x to x + width on the baseline, 14 pt high, space width 2.2.</summary>
        private static LinePiece P(string text, double x, double width, int chunk = -1, double baseline = Base, double height = 14, bool spaceBefore = false) =>
            new(text, (float)x, (float)(x + width), (float)baseline, (float)(baseline + height * 0.8), (float)(baseline - height * 0.2), 2.2f, chunk, spaceBefore);

        private static string[] Text(params LinePiece[] pieces) =>
            [.. ThaiLineBuilder.Build(pieces).Select(line => ThaiLineBuilder.JoinLine(pieces, line))];

        [Fact]
        public void Build_MarkDrawnPastNextConsonant_StaysOnItsOwner()
        {
            // real data: "ศ" 94.7–100.1, "ั" at 100.4, "พ" starts at 100.1 → sorted by x it was "ศพั"
            Assert.Equal(["โทรศัพท์"], Text(
                P("โ", 82.1, 3.1), P("ท", 85.2, 5.6), P("ร", 90.8, 3.9), P("ศ", 94.7, 5.4), P("ั", 100.4, 0),
                P("พ", 100.1, 6.1), P("ท", 106.2, 5.5), P("์", 111.6, 0)));
        }

        [Fact]
        public void Build_ToneAfterUpperVowel_BothFollowConsonant()
        {
            Assert.Equal(["ชื่อ"], Text(P("ช", 10, 5), P("ื", 15.2, 0), P("่", 15.3, 0), P("อ", 15, 5)));
        }

        [Fact]
        public void Build_MarksNeverAddSpaces()
        {
            // "ฝ่ าย" came from a mark sorted between two bases with a gap check on it
            Assert.Equal(["ฝ่าย"], Text(P("ฝ", 10, 5, chunk: 1), P("่", 15.5, 0, chunk: 2), P("า", 15.2, 4, chunk: 3), P("ย", 19.2, 5, chunk: 3)));
        }

        [Fact]
        public void Build_GapBetweenChunks_AddsSpace_InsideChunkOnlyWhereSpaceGlyph()
        {
            Assert.Equal(["PRINCIPLE (BAHT)"], Text(P("(BAHT)", 60, 40, chunk: 2), P("PRINCIPLE", 10, 40, chunk: 1)));
            // letter-spaced year in one operation: wide gaps, no space; a space glyph in the operation = one space
            Assert.Equal(["2566 AB"], Text(P("2", 10, 4, 1), P("5", 17, 4, 1), P("6", 24, 4, 1), P("6", 31, 4, 1), P("AB", 40, 8, 1, spaceBefore: true)));
        }

        [Fact]
        public void Build_PrecedingVowel_NeverFollowedBySpace()
        {
            Assert.Equal(["ใน"], Text(P("ใ", 10, 3, chunk: 1), P("น", 20, 5, chunk: 2)));
        }

        [Fact]
        public void Build_SpaceGlyphs_AreNotPieces()
        {
            // a template draws a run of spaces over the variable year — they must not land between its digits
            Assert.Equal(["2566"], Text(P("2", 10, 4, 1), P(" ", 11, 2, 2), P("5", 14, 4, 1), P(" ", 15, 2, 2), P("6", 18, 4, 1), P("6", 22, 4, 1)));
        }

        [Fact]
        public void Build_FakeBoldDuplicates_Dropped()
        {
            // the same text drawn twice 0.3 pt apart: กรุง + กรุง → กรุง (marks of the copy go to the original, then dedupe)
            Assert.Equal(["กรุง"], Text(
                P("ก", 10, 5), P("ร", 15, 4), P("ุ", 18.9, 0), P("ง", 19, 5),
                P("ก", 10.3, 5), P("ร", 15.3, 4), P("ุ", 19.2, 0), P("ง", 19.3, 5)));
        }

        [Fact]
        public void Build_RepeatedLettersNextToEachOther_Kept()
        {
            Assert.Equal(["Call"], Text(P("C", 10, 3), P("a", 13, 2.5), P("l", 15.5, 1.24), P("l", 16.74, 1.24)));
        }

        [Fact]
        public void Build_ZeroWidthSaraAm_FollowsConsonant()
        {
            // legacy font: "จ" then a zero-width "ำ" then "า" at nearly the same x → normalizer then turns "ำา" into "ำ"
            Assert.Equal(["จำากัด"], Text(P("จ", 162.8, 5.35), P("ำ", 168.15, 0), P("า", 168.06, 4.86), P("ก", 172.84, 5.6), P("ั", 178.44, 0), P("ด", 178.35, 5.84)));
        }

        [Fact]
        public void Build_StampOnSameBaseline_SeparateLine()
        {
            var lines = Text(P("ก", 10, 5), P("ข", 15, 5), P("สำเนา", 12, 200, baseline: Base + 1.5f, height: 120), P("ค", 20, 5));

            Assert.Equal(2, lines.Length);
            Assert.Contains("กขค", lines);
            Assert.Contains("สำเนา", lines);
        }

        [Fact]
        public void Build_LinesTopToBottom()
        {
            Assert.Equal(["บน", "ล่าง"], Text(P("ล", 10, 5, baseline: 600), P("่", 15.1, 0, baseline: 600), P("า", 15, 4, baseline: 600), P("ง", 19, 5, baseline: 600), P("บ", 10, 5), P("น", 15, 5)));
        }

        [Fact]
        public void Build_MarkBeforeItsBaseInContentOrder_FindsConsonantUnderIt()
        {
            Assert.Equal(["กี"], Text(P("ี", 14, 0), P("ก", 10, 5)));
        }

        [Fact]
        public void Build_MarkAfterPrecedingVowel_SkipsVowelToConsonant()
        {
            // "ประโยชน์ใน": the "์" of "น" is drawn after "ใ"
            Assert.Equal(["น์ใน"], Text(P("น", 10, 5, chunk: 1), P("ใ", 15, 3, chunk: 1), P("์", 15.1, 0, chunk: 1), P("น", 18, 5, chunk: 1)));
        }

        [Fact]
        public void Build_OrphanMarkOfCutOffConsonant_Dropped()
        {
            // the area cuts "วิศวกรรม" after "ว": its "ิ" (at the end of ว = start of ศ) has no consonant to sit on
            Assert.Equal(["ศว"], Text(P("ิ", 10.1, 0), P("ศ", 10, 5), P("ว", 15, 5)));
            Assert.Empty(Text(P("่", 10, 0)));
        }

        [Fact]
        public void Build_PuaMark_TreatedAsMark()
        {
            Assert.Equal(["ก"], Text(P("ก", 10, 5), P("", 15.2, 0)));
            Assert.True(ThaiLineBuilder.IsMarkPiece(""));
            Assert.False(ThaiLineBuilder.IsMarkPiece("กั"));
            Assert.True(ThaiLineBuilder.IsMarkLike("ำ", 0));
            Assert.False(ThaiLineBuilder.IsMarkLike("ำ", 5));
            Assert.False(ThaiLineBuilder.IsMarkLike("", 0));
        }

        [Fact]
        public void WordSpace_Rules()
        {
            var sb = new StringBuilder("ab");
            Assert.True(ThaiLineBuilder.WordSpace(10, 2, 1, 12, 2, false, "c", sb));     // gap 2 > 1, other chunk
            Assert.False(ThaiLineBuilder.WordSpace(10, 2, 1, 12, 1, false, "c", sb));    // same chunk, no space glyph
            Assert.True(ThaiLineBuilder.WordSpace(10, 2, 1, 10, 1, true, "c", sb));      // space glyph before it
            Assert.False(ThaiLineBuilder.WordSpace(10, 0, 1, 50, 2, false, "c", sb));    // no space width
            Assert.False(ThaiLineBuilder.WordSpace(10, 2, 1, 12, 2, false, " c", sb));   // text starts with space
            Assert.False(ThaiLineBuilder.WordSpace(10, 2, 1, 12, 2, true, "c", new StringBuilder()));
            Assert.False(ThaiLineBuilder.WordSpace(10, 2, 1, 12, 2, true, "c", new StringBuilder("a ")));
        }
    }
}
