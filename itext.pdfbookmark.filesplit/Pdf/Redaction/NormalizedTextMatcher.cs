using System.Text;
using System.Text.RegularExpressions;
using iText.Kernel.Colors;
using iText.Kernel.Pdf.Canvas.Parser;
using iText.Kernel.Pdf.Canvas.Parser.Data;
using iText.Kernel.Pdf.Canvas.Parser.Listener;
using iText.PdfCleanup.Autosweep;
using Rectangle = iText.Kernel.Geom.Rectangle;
using Vector = iText.Kernel.Geom.Vector;

namespace itext.pdfbookmark.filesplit.Pdf.Redaction
{
    /// <summary>One glyph on the page: text (usually 1 char), box in PDF coordinates, baseline Y and the font's space width.</summary>
    /// <remarks>
    /// Chunk = the text-show operation it came from (-1 = unknown); SpaceBefore = the PDF had a space glyph before it in the
    /// same operation (space glyphs are not kept as glyphs). Inside one operation a word space comes only from SpaceBefore.
    /// </remarks>
    public sealed record Glyph(string Text, Rectangle Box, float Baseline, float SpaceWidth, int Chunk = -1, bool SpaceBefore = false);

    /// <summary>One regex match on one text line: the matched (normalized) text and the union of its glyph boxes.</summary>
    public sealed record GlyphMatch(string Text, Rectangle Box);

    /// <summary>
    /// Runs a regex on page text after <see cref="ThaiTextNormalizer"/> fixes broken Thai (sara am, PUA tone marks,
    /// U+0E00 spaces, spaces before vowels) and maps each match back to the boxes of the glyphs it came from.
    /// pdfSweep's RegexBasedCleanupStrategy matches the raw text, so Thai words written with such fonts are never found.
    /// Lines and word spaces are built with the same rules as split --probe (<see cref="SplitTextProbe"/>).
    /// </summary>
    public static class NormalizedTextMatcher
    {
        /// <summary>Marks a char of the page text that has no glyph (inserted word space or line break).</summary>
        private const int NoGlyph = -1;

        public static List<GlyphMatch> Find(IReadOnlyList<Glyph> glyphs, Regex pattern)
        {
            ArgumentNullException.ThrowIfNull(glyphs);
            ArgumentNullException.ThrowIfNull(pattern);
            if (glyphs.Count == 0) return [];

            var lineOf = new int[glyphs.Count];
            var (raw, rawGlyph) = BuildText(glyphs, lineOf);

            var sourceIndex = new List<int>(raw.Length);
            string text = ThaiTextNormalizer.Normalize(raw, sourceIndex);

            var result = new List<GlyphMatch>();
            foreach (Match match in pattern.Matches(text))
            {
                if (match.Length == 0) continue;
                int first = sourceIndex[match.Index];
                int last = sourceIndex[match.Index + match.Length - 1];
                AddLineBoxes(result, match.Value, glyphs, lineOf, rawGlyph, first, last);
            }
            return result;
        }

        /// <summary>Page text (lines top to bottom, glyphs left to right) and, for each char, the glyph it came from.</summary>
        private static (string Text, List<int> RawGlyph) BuildText(IReadOnlyList<Glyph> glyphs, int[] lineOf)
        {
            var sb = new StringBuilder(glyphs.Count + 16);
            var rawGlyph = new List<int>(glyphs.Count + 16);
            int line = 0;
            foreach (var group in GroupLines(glyphs))
            {
                if (line > 0)
                {
                    sb.Append('\n');
                    rawGlyph.Add(NoGlyph);
                }

                Glyph? previous = null;
                float previousRight = 0;   // end of the previous base or of a mark drawn past it
                foreach (int index in group)
                {
                    var glyph = glyphs[index];
                    lineOf[index] = line;
                    bool mark = ThaiLineBuilder.IsMarkLike(glyph.Text, glyph.Box.GetWidth());
                    if (!mark && previous != null && NeedsSpace(previous, previousRight, glyph, sb))
                    {
                        sb.Append(' ');
                        rawGlyph.Add(NoGlyph);
                    }
                    foreach (char c in glyph.Text)
                    {
                        sb.Append(c);
                        rawGlyph.Add(index);
                    }
                    if (mark)
                    {
                        previousRight = Math.Max(previousRight, glyph.Box.GetRight());
                    }
                    else
                    {
                        previous = glyph;   // word gaps are measured from base glyphs only
                        previousRight = glyph.Box.GetRight();
                    }
                }
                line++;
            }
            return (sb.ToString(), rawGlyph);
        }

        /// <summary>Gap wider than half a space of the font = word space (same rule as SplitTextProbe.JoinChunks).</summary>
        internal static bool NeedsSpace(Glyph previous, Glyph current, StringBuilder sb) =>
            NeedsSpace(previous, previous.Box.GetRight(), current, sb);

        /// <summary>Word space after <paramref name="previous"/> base whose marks may reach to <paramref name="previousRight"/>.</summary>
        internal static bool NeedsSpace(Glyph previous, float previousRight, Glyph current, StringBuilder sb) =>
            ThaiLineBuilder.WordSpace(previousRight, previous.SpaceWidth, previous.Chunk,
                current.Box.GetLeft(), current.Chunk, current.SpaceBefore, current.Text, sb);

        /// <summary>
        /// Glyphs of one text-show operation (content order): space glyphs are dropped and remembered on the next glyph
        /// (<see cref="Glyph.SpaceBefore"/>), so a run of template spaces drawn over text cannot land between its letters.
        /// </summary>
        internal static IEnumerable<Glyph> GlyphsOf(TextRenderInfo info, int chunk)
        {
            float spaceWidth = info.GetSingleSpaceWidth();
            bool space = false;
            foreach (var character in info.GetCharacterRenderInfos())
            {
                string text = character.GetText();
                if (string.IsNullOrEmpty(text)) continue;
                if (string.IsNullOrWhiteSpace(text))
                {
                    space = true;
                    continue;
                }
                var glyph = ToGlyph(character, spaceWidth, chunk);
                yield return glyph with { SpaceBefore = space, SpaceWidth = LinePiece.SpaceWidthOr(spaceWidth, glyph.Box.GetHeight()) };
                space = false;
            }
        }

        /// <summary>
        /// Lines top to bottom in Thai reading order (<see cref="ThaiLineBuilder"/>): bases left to right, each followed by
        /// its above/below vowels and tone marks; fake-bold duplicates and big stamp text kept out of body lines.
        /// Glyphs must be in content-stream order.
        /// </summary>
        internal static List<List<int>> GroupLines(IReadOnlyList<Glyph> glyphs) =>
            ThaiLineBuilder.Build([.. glyphs.Select(g => new LinePiece(g.Text, g.Box.GetLeft(), g.Box.GetRight(), g.Baseline, g.Box.GetTop(), g.Box.GetBottom(), g.SpaceWidth, g.Chunk, g.SpaceBefore))]);

        /// <summary>Union of the glyph boxes for raw chars first..last, one box per line (a match over 2 lines = 2 boxes).</summary>
        private static void AddLineBoxes(List<GlyphMatch> result, string text, IReadOnlyList<Glyph> glyphs, int[] lineOf, List<int> rawGlyph, int first, int last)
        {
            Rectangle? box = null;
            int boxLine = -1;
            int previousGlyph = NoGlyph;
            for (int r = first; r <= last; r++)
            {
                int g = rawGlyph[r];
                if (g == NoGlyph || g == previousGlyph) continue;
                previousGlyph = g;

                if (box != null && lineOf[g] != boxLine)
                {
                    result.Add(new GlyphMatch(text, box));
                    box = null;
                }
                box = box == null ? glyphs[g].Box.Clone() : Rectangle.GetCommonRectangle(box, glyphs[g].Box);
                boxLine = lineOf[g];
            }
            if (box != null) result.Add(new GlyphMatch(text, box));
        }

        /// <summary>Glyph of every character on the page (box from descent to ascent, same as redact --list).</summary>
        internal static Glyph ToGlyph(TextRenderInfo character, float spaceWidth, int chunk = -1)
        {
            Vector d = character.GetDescentLine().GetStartPoint();
            Vector a = character.GetAscentLine().GetEndPoint();
            float x1 = Math.Min(d.Get(Vector.I1), a.Get(Vector.I1));
            float x2 = Math.Max(d.Get(Vector.I1), a.Get(Vector.I1));
            float y1 = Math.Min(d.Get(Vector.I2), a.Get(Vector.I2));
            float y2 = Math.Max(d.Get(Vector.I2), a.Get(Vector.I2));
            float baseline = character.GetBaseline().GetStartPoint().Get(Vector.I2);
            return new Glyph(character.GetText(), new Rectangle(x1, y1, Math.Max(x2 - x1, 0.1f), Math.Max(y2 - y1, 0.1f)), baseline, spaceWidth, chunk);
        }
    }

    /// <summary>
    /// pdfSweep strategy that finds regex matches with <see cref="NormalizedTextMatcher"/> (Thai-aware) instead of
    /// RegexBasedCleanupStrategy. Holds per-page state: <see cref="PdfAutoSweepTools"/> calls <see cref="Reset"/> after each page.
    /// </summary>
    public sealed class NormalizedRegexCleanupStrategy(Regex pattern, Color? color) : ICleanupStrategy
    {
        private static readonly ICollection<EventType> TextOnly = [EventType.RENDER_TEXT];
        private readonly List<Glyph> _glyphs = [];
        private int _chunk;

        public void EventOccurred(IEventData data, EventType type)
        {
            if (type != EventType.RENDER_TEXT || data is not TextRenderInfo info) return;
            _glyphs.AddRange(NormalizedTextMatcher.GlyphsOf(info, _chunk++));
        }

        public ICollection<EventType> GetSupportedEvents() => TextOnly;

        public ICollection<IPdfTextLocation> GetResultantLocations() =>
            NormalizedTextMatcher.Find(_glyphs, pattern)
                .Select(m => (IPdfTextLocation)new DefaultPdfTextLocation(0, m.Box, m.Text))
                .ToList();

        public Color? GetRedactionColor(IPdfTextLocation location) => color;

        public ICleanupStrategy Reset() => new NormalizedRegexCleanupStrategy(pattern, color);

        /// <summary>Matches on one page (used by redact --probe).</summary>
        public static List<GlyphMatch> FindOnPage(iText.Kernel.Pdf.PdfPage page, Regex pattern)
        {
            var strategy = new NormalizedRegexCleanupStrategy(pattern, null);
            new PdfCanvasProcessor(strategy).ProcessPageContent(page);
            return NormalizedTextMatcher.Find(strategy._glyphs, pattern);
        }
    }
}
