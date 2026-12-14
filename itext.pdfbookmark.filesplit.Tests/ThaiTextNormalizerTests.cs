using itext.pdfbookmark.filesplit.Pdf;

namespace itext.pdfbookmark.filesplit.Tests
{
    /// <summary>ThaiTextNormalizer: แก้อักษรไทยที่ดึงจาก PDF แล้วเพี้ยน (ใช้ใน split --probe และการอ่านค่าในกรอบ)</summary>
    public sealed class ThaiTextNormalizerTests
    {
        [Theory]
        [InlineData("ชำาระเงิน", "ชำระเงิน")]
        [InlineData("ที่ทำางาน", "ที่ทำงาน")]
        [InlineData("น้ำา", "น้ำ")]
        [InlineData("ขั้นตำ่า", "ขั้นต่ำ")]   // zero-width sara am drawn before the tone: "ตำ่า" → "ต่ำ"
        public void Normalize_SaraAmWithExtraAa_RemovesAa(string input, string expected)
        {
            Assert.Equal(expected, ThaiTextNormalizer.Normalize(input));
        }

        [Theory]
        [InlineData("ทํา", "ทำ")]
        [InlineData("นํ้า", "น้ำ")]
        public void Normalize_NikhahitAndAa_ComposesSaraAm(string input, string expected)
        {
            Assert.Equal(expected, ThaiTextNormalizer.Normalize(input));
        }

        [Fact]
        public void Normalize_PuaToneMarks_MapsToStandard()
        {
            Assert.Equal("ผู้ ทร์ ปิ่ ฐ ญ", ThaiTextNormalizer.Normalize("ผู ทร ป  "));
        }

        [Fact]
        public void Normalize_UnassignedThaiCodePoint_BecomesSpace()
        {
            Assert.Equal("PROMISSORY NOTE", ThaiTextNormalizer.Normalize("PROMISSORY฀NOTE"));
        }

        [Fact]
        public void Normalize_ControlChars_RemovedButLineBreaksKept()
        {
            Assert.Equal("j$k\r\na b", ThaiTextNormalizer.Normalize("j\u0001\u0001\f$k\r\na\tb"));
        }

        [Fact]
        public void Normalize_MarkAfterSpaces_JoinsBase()
        {
            Assert.Equal("ตามปกติดังนั้น", ThaiTextNormalizer.Normalize("ตามปกต  ิดังนั้น"));
        }

        [Fact]
        public void Normalize_MarkAfterSpaceFollowingNonThai_KeepsSpace()
        {
            Assert.Equal("(Auto) ิ", ThaiTextNormalizer.Normalize("(Auto) ิ"));
        }

        [Theory]
        [InlineData("1112123451")]
        [InlineData("Account 028-5-03002-6")]
        [InlineData("ชำระเงิน น่ารัก น้ำ ที่ทำงาน")]
        public void Normalize_TextWithoutProblems_ReturnsSameInstance(string input)
        {
            Assert.Same(input, ThaiTextNormalizer.Normalize(input));
        }

        [Fact]
        public void Normalize_Null_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => ThaiTextNormalizer.Normalize(null!));
            Assert.Throws<ArgumentNullException>(() => ThaiTextNormalizer.Normalize(null!, []));
            Assert.Throws<ArgumentNullException>(() => ThaiTextNormalizer.Normalize("x", null!));
        }

        [Theory]
        [InlineData("ทํา", "ทำ", new[] { 0, 2 })]               // ํ + า → ำ points at า
        [InlineData("นํ้า", "น้ำ", new[] { 0, 2, 3 })]           // ํ + ้ + า → ้ำ
        [InlineData("ชำาระ", "ชำระ", new[] { 0, 2, 3, 4 })]      // ำ + า → ำ points at า
        [InlineData("ปกต  ิ", "ปกติ", new[] { 0, 1, 2, 5 })]     // spaces before a vowel removed
        [InlineData("a\u0001\tb", "a b", new[] { 0, 2, 3 })]    // control char dropped, tab → space
        [InlineData("abc", "abc", new[] { 0, 1, 2 })]           // nothing to fix
        public void Normalize_WithSourceIndex_MapsEachOutputCharToSource(string input, string expected, int[] expectedIndex)
        {
            var index = new List<int> { 99 };

            string result = ThaiTextNormalizer.Normalize(input, index);

            Assert.Equal(expected, result);
            Assert.Equal(expectedIndex, index);
            Assert.Equal(ThaiTextNormalizer.Normalize(input), result);
        }
    }
}
