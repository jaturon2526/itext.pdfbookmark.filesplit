using System.Collections;
using System.Globalization;
using System.Text.RegularExpressions;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Tests
{
    public sealed class LocalizationTests : IDisposable
    {
        private static readonly Regex Placeholder = new(@"(?<!\{)\{(\d+)(?:[,:][^}]*)?\}", RegexOptions.None, TimeSpan.FromSeconds(1));
        private static readonly string[] ExpectedRest = { "split", "-i", "a.pdf" };
        private static readonly string[] ThaiArgs = { "split", "--lang", "th", "-i", "a.pdf" };
        private static readonly string[] EqualsArgs = { "--LANG=TH", "help" };
        private static readonly string[] EnglishArgs = { "--lang", "en" };

        public void Dispose() => Lang.Set(Lang.English);   // static: คืนค่าเริ่มต้นให้เทสต์อื่น

        private static Dictionary<string, string> Load(string culture)
        {
            var set = Msg.Resources.GetResourceSet(CultureInfo.GetCultureInfo(culture), createIfNotExists: true, tryParents: false)
                      ?? throw new InvalidOperationException($"no resources for '{culture}'");
            return set.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value!);
        }

        [Fact]
        public void EnglishAndThaiHaveTheSameKeysAndPlaceholders()
        {
            var english = Load("en");
            var thai = Load("th");

            Assert.NotEmpty(english);
            Assert.Empty(english.Keys.Except(thai.Keys));
            Assert.Empty(thai.Keys.Except(english.Keys));
            foreach (var (key, text) in english)
            {
                var expected = Placeholder.Matches(text).Select(m => m.Groups[1].Value).ToHashSet();
                var actual = Placeholder.Matches(thai[key]).Select(m => m.Groups[1].Value).ToHashSet();
                Assert.True(expected.SetEquals(actual), $"placeholders differ: {key}");
            }
        }

        [Fact]
        public void DefaultIsEnglish_LangThSwitchesToThai()
        {
            Assert.Equal("Done", Msg.Get("Menu_Done"));

            var rest = Lang.Apply(ThaiArgs);

            Assert.Equal(ExpectedRest, rest);
            Assert.Equal("เสร็จสิ้น", Msg.Get("Menu_Done"));
            Assert.Equal("ต้องระบุ --x", Msg.F("Arg_Required", "x"));
        }

        [Fact]
        public void LangEqualsSyntaxAndCaseInsensitive()
        {
            var rest = Lang.Apply(EqualsArgs);
            Assert.Equal("help", Assert.Single(rest));
            Assert.Equal("th", Lang.Culture.Name);

            Lang.Apply(EnglishArgs);
            Assert.Equal("en", Lang.Culture.Name);
        }

        [Theory]
        [InlineData("--lang", "jp")]
        [InlineData("--lang=")]
        [InlineData("--lang")]
        public void InvalidLangThrows(params string[] args) =>
            Assert.Throws<ArgumentException>(() => Lang.Apply(args));

        [Fact]
        public void MissingKeyReturnsKey() => Assert.Equal("No_Such_Key", Msg.Get("No_Such_Key"));

        [Fact]
        public void NumbersUseInvariantFormattingInThai()
        {
            Lang.Set(Lang.Thai);
            Assert.Contains("1,234", Msg.F("Split_SumPages", 1234));
        }
    }
}
