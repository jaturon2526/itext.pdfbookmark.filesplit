using System.Globalization;
using System.Text.RegularExpressions;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf.Extraction
{
    /// <summary>A page of a record: a fixed page number (1 = first page) or counted back from the last page (0 = last).</summary>
    public readonly record struct PageRef(bool FromEnd, int Value)
    {
        public static readonly PageRef First = new(false, 1);
        public static readonly PageRef Last = new(true, 0);

        /// <summary>Page number inside a record of <paramref name="count"/> pages (may be outside 1..count).</summary>
        public int Resolve(int count) => FromEnd ? count - Value : Value;

        public override string ToString()
        {
            string number = Value.ToString(CultureInfo.InvariantCulture);
            if (!FromEnd) return number;
            return Value == 0 ? "last" : "last-" + number;
        }
    }

    /// <summary>
    /// Pages of a record that a field or table reads: <c>N</c>, <c>last</c>, <c>last-K</c>, a range <c>A-B</c> of those,
    /// <c>N-</c> (= N-last) or <c>*</c> (= every page). Pages outside the record are skipped.
    /// </summary>
    public sealed record PageSpec(PageRef Start, PageRef End)
    {
        public const int MaxPage = 1_000_000;

        private static readonly Regex Syntax = new(
            @"^(?<a>\d+|last(?:-\d+)?)(?:(?<dash>-)(?<b>\d+|last(?:-\d+)?)?)?$",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));

        public static readonly PageSpec FirstPage = new(PageRef.First, PageRef.First);

        /// <summary>True when the spec is exactly page 1 (required for the --record-by field).</summary>
        public bool IsFirstPageOnly => Start == PageRef.First && End == PageRef.First;

        public static PageSpec Parse(string text)
        {
            string t = (text ?? "").Trim();
            if (t == "*") return new PageSpec(PageRef.First, PageRef.Last);

            var m = Syntax.Match(t);
            if (!m.Success) throw new ArgumentException(Msg.F("Extract_FieldPage", t));

            var start = ParseRef(m.Groups["a"].Value, t);
            var end = start;
            if (m.Groups["b"].Success) end = ParseRef(m.Groups["b"].Value, t);
            else if (m.Groups["dash"].Success) end = PageRef.Last;

            // two fixed pages or two "last" pages can be checked now; mixed forms depend on the record length
            bool reversed = start.FromEnd == end.FromEnd && (start.FromEnd ? start.Value < end.Value : start.Value > end.Value);
            return reversed ? throw new ArgumentException(Msg.F("Extract_FieldPage", t)) : new PageSpec(start, end);
        }

        private static PageRef ParseRef(string token, string whole)
        {
            bool fromEnd = token.StartsWith("last", StringComparison.OrdinalIgnoreCase);
            string number = token;
            if (fromEnd) number = token.Length > 4 ? token[5..] : "0";
            if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int value)
                || value > MaxPage || (!fromEnd && value < 1))
            {
                throw new ArgumentException(Msg.F("Extract_FieldPage", whole));
            }
            return new PageRef(fromEnd, value);
        }

        /// <summary>Absolute page numbers (ascending) for a record on pages startPage..endPage.</summary>
        public IEnumerable<int> Resolve(int startPage, int endPage)
        {
            int count = endPage - startPage + 1;
            int first = Math.Max(1, Start.Resolve(count));
            int last = Math.Min(count, End.Resolve(count));
            for (int page = first; page <= last; page++) yield return startPage + page - 1;
        }

        public override string ToString() => Start == End ? Start.ToString() : $"{Start}-{End}";
    }
}
