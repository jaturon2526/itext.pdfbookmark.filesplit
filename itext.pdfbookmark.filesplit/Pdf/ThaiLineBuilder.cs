using System.Text;

namespace itext.pdfbookmark.filesplit.Pdf
{
    /// <summary>
    /// A piece of text on the page in content-stream order: usually a single glyph.
    /// Coordinates in PDF user space (points, y up); Top/Bottom = ascent/descent; SpaceWidth = the font's space;
    /// Chunk = the text-show operation it came from: glyphs of one operation get a word space only where the PDF
    /// has a space glyph (SpaceBefore), so letter-spaced text such as a year "2566" stays together.
    /// Space glyphs themselves are not pieces: a template often draws a run of spaces over variable text, and sorted
    /// by x those spaces would land between its letters.
    /// </summary>
    internal sealed record LinePiece(string Text, float Left, float Right, float Baseline, float Top, float Bottom, float SpaceWidth,
        int Chunk = -1, bool SpaceBefore = false)
    {
        public float Height => Top - Bottom;

        public float Width => Right - Left;

        /// <summary>
        /// The font's space width, or a quarter of the text height when the font reports none (subset Identity-H fonts
        /// without a space glyph) — without it no word space could ever be found between operations.
        /// </summary>
        public static float SpaceWidthOr(float spaceWidth, float height) => spaceWidth > 0 ? spaceWidth : Math.Max(0, height) / 4;

        /// <summary>Every glyph of a text-show operation as a piece (empty and space glyphs skipped, see <see cref="SpaceBefore"/>).</summary>
        public static IEnumerable<LinePiece> FromTextRenderInfo(iText.Kernel.Pdf.Canvas.Parser.Data.TextRenderInfo info, int chunk = -1)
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
                var baseline = character.GetBaseline();
                float x1 = baseline.GetStartPoint().Get(iText.Kernel.Geom.Vector.I1);
                float x2 = baseline.GetEndPoint().Get(iText.Kernel.Geom.Vector.I1);
                float y = baseline.GetStartPoint().Get(iText.Kernel.Geom.Vector.I2);
                float ascent = character.GetAscentLine().GetStartPoint().Get(iText.Kernel.Geom.Vector.I2);
                float descent = character.GetDescentLine().GetStartPoint().Get(iText.Kernel.Geom.Vector.I2);
                float top = Math.Max(ascent, descent);
                float bottom = Math.Min(ascent, descent);
                yield return new LinePiece(text, Math.Min(x1, x2), Math.Max(x1, x2), y, top, bottom, SpaceWidthOr(spaceWidth, top - bottom), chunk, space);
                space = false;
            }
        }
    }

    /// <summary>
    /// Builds text lines in Thai reading order from pieces in content-stream order. Sorting by x alone breaks Thai:
    /// <list type="bullet">
    /// <item>above/below vowels and tone marks are zero-width glyphs drawn at the right edge of their consonant, often a
    /// hair right of where the next consonant starts — sorted by x they land after the next consonant
    /// (โทรศัพท์ → โทรศพทั์) and the gap rule adds spaces (ฝ่าย → ฝ่ าย). Marks therefore follow their owner
    /// (the base drawn just before them), not their x. Legacy fonts also draw sara am as a zero-width "ำ" + "า".</item>
    /// <item>"bold" made by drawing the same text twice at (almost) the same place interleaves both copies
    /// (กรุงศรี → กกรรงงุุศศรรีี): the copy is dropped and its marks go to the original.</item>
    /// <item>large text (a "สำเนา" stamp) on nearly the same baseline as body text is not merged into that line.</item>
    /// </list>
    /// </summary>
    internal static class ThaiLineBuilder
    {
        /// <summary>Pieces whose baselines differ by at most this many points are on the same line.</summary>
        public const float LineTolerance = 2f;

        /// <summary>Pieces on one line must not differ in height by more than this factor (stamps, big titles).</summary>
        private const float MaxHeightRatio = 1.8f;

        /// <summary>
        /// A copy of a piece at most this far away (points, and never more than half the glyph's width, so "ll" stays
        /// two letters) is a fake-bold duplicate.
        /// </summary>
        private const float DuplicateDistance = 1f;

        /// <summary>Narrower than this (points) = a zero-width glyph drawn over the previous one.</summary>
        private const float ZeroWidth = 0.3f;

        public static bool IsMark(char c) =>
            c == 'ั' || (c >= 'ิ' && c <= 'ฺ') || (c >= '็' && c <= '๎') || (c >= '' && c <= '');

        /// <summary>True when every character of the text is a Thai combining mark.</summary>
        public static bool IsMarkPiece(string text) => !string.IsNullOrEmpty(text) && text.All(IsMark);

        /// <summary>
        /// A piece that belongs to the base before it: a combining mark, or any Thai vowel/sign drawn with zero width
        /// (legacy fonts draw sara am "ำ" as a zero-width glyph followed by "า").
        /// </summary>
        public static bool IsMarkLike(string text, float width) =>
            IsMarkPiece(text) || (width < ZeroWidth && !string.IsNullOrEmpty(text) && text.All(c => c >= 'ะ' && c <= '๎'));

        private static bool IsMarkLike(LinePiece piece) => IsMarkLike(piece.Text, piece.Width);

        /// <summary>
        /// Lines top to bottom; each line = indices into <paramref name="pieces"/> in reading order
        /// (bases left to right, each followed by its marks in content order). Fake-bold duplicates are left out.
        /// </summary>
        public static List<List<int>> Build(IReadOnlyList<LinePiece> pieces)
        {
            ArgumentNullException.ThrowIfNull(pieces);
            var lines = new List<Line>();
            var lineOf = new Line?[pieces.Count];
            var baseOf = new int[pieces.Count];   // a fake-bold duplicate points to the base it copies
            var marks = new List<int>();

            for (int i = 0; i < pieces.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(pieces[i].Text)) continue;
                if (IsMarkLike(pieces[i]))
                {
                    marks.Add(i);
                    continue;
                }
                var line = lines.Find(l => l.Accepts(pieces[i]));
                if (line is null)
                {
                    line = new Line(pieces[i]);
                    lines.Add(line);
                }
                lineOf[i] = line;
                int original = line.DuplicateOf(pieces, pieces[i]);
                baseOf[i] = original >= 0 ? original : i;
                if (original < 0) line.Bases.Add(i);
            }

            foreach (int m in marks) AttachMark(pieces, lines, lineOf, baseOf, m);

            var result = new List<List<int>>(lines.Count);
            foreach (var line in lines.OrderByDescending(l => l.Baseline))
            {
                var ordered = new List<int>();
                foreach (int b in line.Bases.OrderBy(b => pieces[b].Left).ThenBy(b => b))
                {
                    ordered.Add(b);
                    if (line.Marks.TryGetValue(b, out var owned)) ordered.AddRange(owned);
                }
                result.Add(ordered);
            }
            return result;
        }

        /// <summary>
        /// Text of a line: pieces in the order of <see cref="Build"/>; a space only between two bases whose gap is wider
        /// than half a space of the font (marks never add or receive a space).
        /// </summary>
        public static string JoinLine(IReadOnlyList<LinePiece> pieces, IReadOnlyList<int> line)
        {
            ArgumentNullException.ThrowIfNull(pieces);
            ArgumentNullException.ThrowIfNull(line);
            var sb = new StringBuilder();
            LinePiece? previousBase = null;
            float previousRight = 0;   // end of the previous base or of a mark drawn past it
            foreach (int index in line)
            {
                var piece = pieces[index];
                if (IsMarkLike(piece))
                {
                    sb.Append(piece.Text);
                    previousRight = Math.Max(previousRight, piece.Right);
                    continue;
                }
                if (previousBase != null
                    && WordSpace(previousRight, previousBase.SpaceWidth, previousBase.Chunk, piece.Left, piece.Chunk, piece.SpaceBefore, piece.Text, sb))
                {
                    sb.Append(' ');
                }
                sb.Append(piece.Text);
                previousBase = piece;
                previousRight = piece.Right;
            }
            return sb.ToString();
        }

        /// <summary>
        /// Word space between two base pieces: never at the start, after a space or after เ แ โ ใ ไ; always where the PDF had a
        /// space glyph; inside one text-show operation only there; between operations when the gap is wider than half a
        /// space of the font (same rule as iText's LocationTextExtractionStrategy).
        /// </summary>
        public static bool WordSpace(float previousRight, float spaceWidth, int previousChunk, float currentLeft, int currentChunk,
            bool spaceBefore, string currentText, StringBuilder sb)
        {
            if (sb.Length == 0 || char.IsWhiteSpace(sb[^1]) || IsPrecedingVowel(sb[^1])) return false;
            if (currentText.Length == 0 || char.IsWhiteSpace(currentText[0])) return false;
            if (spaceBefore) return true;
            if (previousChunk >= 0 && previousChunk == currentChunk) return false;
            return spaceWidth > 0 && currentLeft - previousRight > spaceWidth / 2;
        }

        /// <summary>เ แ โ ใ ไ are written before the consonant they belong to: never followed by a word space.</summary>
        public static bool IsPrecedingVowel(char c) => c is >= 'เ' and <= 'ไ';

        /// <summary>
        /// Owner of a mark: the base drawn just before it (content order) when the mark sits on that base (up to a little
        /// right of its end); otherwise the base on the line whose span holds the mark's x, or the nearest one.
        /// </summary>
        private static void AttachMark(IReadOnlyList<LinePiece> pieces, List<Line> lines, Line?[] lineOf, int[] baseOf, int mark)
        {
            var piece = pieces[mark];
            float x = piece.Left;
            float stackRight = float.MinValue;   // end of marks drawn between the owner and this mark (stacked marks with a width)
            for (int i = mark - 1; i >= 0; i--)
            {
                if (lineOf[i] is not { } line)   // marks and empty pieces
                {
                    if (IsMarkLike(pieces[i])) stackRight = Math.Max(stackRight, pieces[i].Right);
                    continue;
                }
                var owner = pieces[i];   // a fake-bold copy: its own position, but the mark goes to the base it copies
                if (Math.Abs(owner.Baseline - piece.Baseline) > LineTolerance) break;
                if (!CanCarryMark(owner)) continue;   // e.g. "ใ" drawn before the "์" of the consonant before it
                float reach = Math.Max(2f, owner.Height * 0.3f);
                if (x >= owner.Left - reach && x <= Math.Max(owner.Right, stackRight) + reach)
                {
                    line.Own(pieces, baseOf[i], mark);
                    return;
                }
                break;
            }

            // drawn before its base (rare): the consonant whose span holds the mark. No such consonant = its base is outside
            // the area being read (a box that cuts a word) — an orphan mark is noise and is dropped.
            var candidates = lines
                .Where(l => Math.Abs(l.Baseline - piece.Baseline) <= LineTolerance)
                .SelectMany(l => l.Bases.Where(b => CanCarryMark(pieces[b])).Select(b => (Line: l, Base: b)))
                .Where(c => SitsOn(pieces[c.Base], x))
                .ToList();
            if (candidates.Count == 0) return;
            var best = candidates.MinBy(c => Distance(pieces[c.Base], x));
            best.Line.Own(pieces, best.Base, mark);
        }

        /// <summary>A mark not drawn right after its base may lie this far (points) past the end of the consonant it sits on.</summary>
        private const float OrphanTolerance = 1f;

        /// <summary>
        /// A mark sits on a consonant when its x is in the right part of the consonant (marks are drawn at the end of their
        /// consonant); a mark at the very start of a consonant belongs to the letter before it (cut off by the read area).
        /// </summary>
        private static bool SitsOn(LinePiece consonant, float x) =>
            x >= consonant.Left + consonant.Width * 0.3f && x <= consonant.Right + OrphanTolerance;

        /// <summary>Thai vowels above/below and tone marks sit on a consonant (ก–ฮ, incl. ฤ ฦ), never on a vowel, digit or space.</summary>
        private static bool CanCarryMark(LinePiece piece) => piece.Text.Length > 0 && piece.Text[^1] is >= 'ก' and <= 'ฮ';

        private static float Distance(LinePiece p, float x) => Math.Max(0, Math.Max(p.Left - x, x - p.Right));

        private sealed class Line(LinePiece first)
        {
            private readonly float _height = Math.Max(first.Height, 0.1f);

            public float Baseline { get; } = first.Baseline;

            public List<int> Bases { get; } = [];

            /// <summary>Marks per owner base index, in content order.</summary>
            public Dictionary<int, List<int>> Marks { get; } = [];

            public bool Accepts(LinePiece piece)
            {
                if (Math.Abs(piece.Baseline - Baseline) > LineTolerance) return false;
                float h = Math.Max(piece.Height, 0.1f);
                float ratio = h > _height ? h / _height : _height / h;
                return ratio <= MaxHeightRatio;
            }

            /// <summary>Index of the base this piece copies (fake bold: same text at almost the same place), or -1.</summary>
            public int DuplicateOf(IReadOnlyList<LinePiece> pieces, LinePiece piece)
            {
                float limit = DuplicateLimit(piece);
                int found = Bases.FindLastIndex(b => SameSpot(pieces[b], piece, limit));
                return found < 0 ? -1 : Bases[found];
            }

            /// <summary>Gives the mark to its owner base; a fake-bold copy of a mark the base already has is dropped.</summary>
            public void Own(IReadOnlyList<LinePiece> pieces, int owner, int mark)
            {
                if (!Marks.TryGetValue(owner, out var list)) Marks[owner] = list = [];
                var piece = pieces[mark];
                if (!list.Exists(m => SameSpot(pieces[m], piece, DuplicateLimit(piece)))) list.Add(mark);
            }

            /// <summary>Distance two copies of a piece may be apart and still be a fake-bold duplicate.</summary>
            private static float DuplicateLimit(LinePiece piece) =>
                piece.Width < ZeroWidth ? DuplicateDistance / 2 : Math.Min(DuplicateDistance, piece.Width / 2);

            private static bool SameSpot(LinePiece a, LinePiece b, float limit) =>
                a.Text == b.Text && Math.Abs(a.Left - b.Left) <= limit && Math.Abs(a.Baseline - b.Baseline) <= DuplicateDistance;
        }
    }
}
