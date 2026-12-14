using System.Text;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;
using iText.Kernel.Pdf.Canvas.Parser.Data;
using iText.Kernel.Pdf.Canvas.Parser.Listener;
using itext.pdfbookmark.filesplit.Pdf.Redaction;
using Rectangle = iText.Kernel.Geom.Rectangle;

namespace itext.pdfbookmark.filesplit.Pdf.Extraction
{
    /// <summary>A word in a --probe-region box: x of its left edge from the left of the crop box (points) and its text.</summary>
    public sealed record ProbeWord(float X, string Text);

    /// <summary>One text line in a --probe-region box: top of the line from the top of the crop box (points) and its words.</summary>
    public sealed record ProbeWordLine(float Top, IReadOnlyList<ProbeWord> Words);

    /// <summary>
    /// Reads tables of the extract command from the glyphs (single characters with boxes) of each page.
    /// Glyphs are collected once per page and kept until <see cref="Clear"/>, so several tables or blocks on one
    /// page parse the content stream once. One instance per <see cref="PdfDocument"/> and thread.
    /// </summary>
    public sealed class TableReader(PdfDocument document)
    {
        private readonly Dictionary<int, List<Glyph>> _glyphs = [];

        /// <summary>Forget the glyphs of pages read so far (call between records to keep memory flat).</summary>
        public void Clear() => _glyphs.Clear();

        /// <summary>Rows of a table for the record on pages startPage..endPage: by page, then block (file order), then top to bottom.</summary>
        public List<TableRow> Read(ExtractTable table, int startPage, int endPage)
        {
            ArgumentNullException.ThrowIfNull(table);
            var pages = table.Blocks.SelectMany(b => b.Pages.Resolve(startPage, endPage)).Distinct().Order();
            var rows = new List<TableRow>();
            foreach (int page in pages)
            {
                foreach (var block in table.Blocks.Where(b => b.Pages.Resolve(startPage, endPage).Contains(page)))
                {
                    rows.AddRange(ReadBlock(block, table.Columns.Count, page));
                }
            }
            return rows;
        }

        private List<TableRow> ReadBlock(TableBlock block, int columnCount, int pageNumber)
        {
            var page = document.GetPage(pageNumber);
            var crop = page.GetCropBox();
            var rect = SplitTextPlanner.ToRectangle(page, block.Region);
            var inside = GlyphsIn(GlyphsOf(pageNumber), rect);
            float[] starts = [.. block.ColumnX.Select(x => crop.GetLeft() + x)];

            var rows = new List<TableRow>();
            string?[]? current = null;
            foreach (var line in NormalizedTextMatcher.GroupLines(inside))
            {
                string?[] cells = Cells(inside, line, starts, columnCount);
                string? key = cells[block.KeyColumn];
                if (key is null)
                {
                    if (block.Wrap && current != null) Append(current, cells);   // continuation of a wrapped row
                    continue;   // without wrap: notes / footers under the table are not data
                }
                if (block.Key != null && !block.Key.IsMatch(key))
                {
                    current = null;   // header / total line ends the current row
                    continue;
                }
                current = cells;
                rows.Add(new TableRow(pageNumber, current));
            }
            return rows;
        }

        /// <summary>
        /// One cell per column: each base glyph goes to the column holding its centre x and its marks (Thai vowels above/below,
        /// tone marks — they follow it in the line order) go with it; word spaces as in --probe.
        /// </summary>
        private static string?[] Cells(List<Glyph> glyphs, List<int> line, float[] starts, int columnCount)
        {
            var builders = new StringBuilder?[columnCount];
            var previous = new Glyph?[columnCount];
            var right = new float[columnCount];   // end of the previous base (or a mark drawn past it) per column
            int column = 0;
            foreach (int index in line)
            {
                var glyph = glyphs[index];
                bool mark = ThaiLineBuilder.IsMarkLike(glyph.Text, glyph.Box.GetWidth());
                if (!mark) column = ColumnOf(glyph.Box.GetX() + glyph.Box.GetWidth() / 2, starts);
                var sb = builders[column] ??= new StringBuilder();
                if (!mark && previous[column] is { } before && NormalizedTextMatcher.NeedsSpace(before, right[column], glyph, sb)) sb.Append(' ');
                sb.Append(glyph.Text);
                right[column] = mark ? Math.Max(right[column], glyph.Box.GetRight()) : glyph.Box.GetRight();
                if (!mark) previous[column] = glyph;
            }

            var cells = new string?[columnCount];
            for (int i = 0; i < columnCount; i++)
            {
                if (builders[i] is null) continue;
                string text = ExtractField.CollapseWhitespace(ThaiTextNormalizer.Normalize(builders[i]!.ToString()));
                cells[i] = text.Length == 0 ? null : text;
            }
            return cells;
        }

        private static int ColumnOf(float centerX, float[] starts)
        {
            for (int i = starts.Length - 1; i > 0; i--)
            {
                if (centerX >= starts[i]) return i;
            }
            return 0;   // left of the first column (still inside the box) = first column
        }

        private static void Append(string?[] row, string?[] more)
        {
            for (int i = 0; i < row.Length; i++)
            {
                if (more[i] is { } text) row[i] = row[i] is null ? text : row[i] + " " + text;
            }
        }

        /// <summary>Words of every line in a box (extract --probe-region), x relative to the crop box left.</summary>
        public List<ProbeWordLine> Words(int pageNumber, TextRegion region)
        {
            var page = document.GetPage(pageNumber);
            var crop = page.GetCropBox();
            var inside = GlyphsIn(GlyphsOf(pageNumber), SplitTextPlanner.ToRectangle(page, region));

            var lines = new List<ProbeWordLine>();
            foreach (var line in NormalizedTextMatcher.GroupLines(inside))
            {
                var words = new List<ProbeWord>();
                var sb = new StringBuilder();
                Glyph? previous = null;
                float x = 0;
                foreach (int index in line)
                {
                    var glyph = inside[index];
                    if (string.IsNullOrWhiteSpace(glyph.Text))
                    {
                        Flush(words, sb, x);   // a space glyph ends the word
                    }
                    else if (ThaiLineBuilder.IsMarkLike(glyph.Text, glyph.Box.GetWidth()))
                    {
                        sb.Append(glyph.Text);   // a mark belongs to the base before it, never starts a word
                        continue;
                    }
                    else
                    {
                        if (sb.Length > 0 && previous != null && NormalizedTextMatcher.NeedsSpace(previous, glyph, sb)) Flush(words, sb, x);
                        if (sb.Length == 0) x = glyph.Box.GetX() - crop.GetLeft();
                        sb.Append(glyph.Text);
                    }
                    previous = glyph;
                }
                Flush(words, sb, x);
                if (words.Count > 0)
                {
                    float top = crop.GetTop() - inside[line[0]].Baseline;
                    lines.Add(new ProbeWordLine(top, words));
                }
            }
            return lines;
        }

        private static void Flush(List<ProbeWord> words, StringBuilder sb, float x)
        {
            if (sb.Length == 0) return;
            string text = ThaiTextNormalizer.Normalize(sb.ToString()).Trim();
            if (text.Length > 0) words.Add(new ProbeWord(x, text));
            sb.Clear();
        }

        private List<Glyph> GlyphsOf(int pageNumber)
        {
            if (_glyphs.TryGetValue(pageNumber, out var cached)) return cached;
            var collector = new GlyphCollector();
            new PdfCanvasProcessor(collector).ProcessPageContent(document.GetPage(pageNumber));
            _glyphs[pageNumber] = collector.Glyphs;
            return collector.Glyphs;
        }

        /// <summary>Glyphs whose baseline lies in the box (same rule as region text) and whose centre x is inside it.</summary>
        private static List<Glyph> GlyphsIn(List<Glyph> glyphs, Rectangle rect) =>
            [.. glyphs.Where(g =>
            {
                float cx = g.Box.GetX() + g.Box.GetWidth() / 2;
                return g.Baseline >= rect.GetBottom() && g.Baseline <= rect.GetTop() && cx >= rect.GetLeft() && cx <= rect.GetRight();
            })];

        private sealed class GlyphCollector : IEventListener
        {
            private int _chunk;

            public List<Glyph> Glyphs { get; } = [];

            public void EventOccurred(IEventData data, EventType type)
            {
                if (type != EventType.RENDER_TEXT || data is not TextRenderInfo info) return;
                Glyphs.AddRange(NormalizedTextMatcher.GlyphsOf(info, _chunk++));
            }

            public ICollection<EventType> GetSupportedEvents() => [EventType.RENDER_TEXT];
        }
    }
}
