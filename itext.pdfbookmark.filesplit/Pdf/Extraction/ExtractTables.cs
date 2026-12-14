using System.Globalization;
using System.Text.RegularExpressions;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf.Extraction
{
    /// <summary>
    /// One box of a table on the pages <see cref="Pages"/>: column i starts at <see cref="ColumnX"/>[i] (points from the
    /// left of the crop box) and ends where the next column starts (the last one at the right edge of the box).
    /// A line whose key column matches <see cref="Key"/> (any text when null) starts a row. A line with an empty key
    /// column is appended to the current row when <see cref="Wrap"/> is set (wrapped cells), otherwise skipped.
    /// </summary>
    public sealed record TableBlock(PageSpec Pages, TextRegion Region, IReadOnlyList<float> ColumnX, int KeyColumn, Regex? Key, bool Wrap = false);

    /// <summary>A table of the extract command: one or more blocks with the same columns (e.g. a table printed in two halves).</summary>
    public sealed record ExtractTable(string Name, IReadOnlyList<string> Columns, IReadOnlyList<TableBlock> Blocks);

    /// <summary>One table row: the page it starts on and one cell per column (null = empty).</summary>
    public sealed record TableRow(int Page, IReadOnlyList<string?> Cells);

    /// <summary>
    /// Parses table lines: <c>table Name | pages:left,top,width,height | Col=x, Col=x | keyColumn [wrap] | key regex</c>
    /// ("wrap" after the key column = lines with an empty key column continue the row above).
    /// </summary>
    internal static class ExtractTableLine
    {
        public const string Prefix = "table ";

        /// <summary>Word after the key column that turns on wrapped-cell rows.</summary>
        public const string WrapKeyword = "wrap";

        /// <summary>Sheet/file name limit: Excel allows 31 characters in a sheet name.</summary>
        public const int MaxNameLength = 31;

        /// <summary>Column names every child table already has.</summary>
        public static readonly IReadOnlyList<string> ReservedColumns = ["file", "record", "page", "row"];

        /// <summary>Name of the main sheet in Excel output (a table cannot use it).</summary>
        public const string MainSheet = "Records";

        private static readonly char[] BadNameChars = [.. "[]:*?/\\".ToCharArray().Concat(Path.GetInvalidFileNameChars()).Distinct()];

        public static bool IsTableLine(string line) => line.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

        public static (string Name, IReadOnlyList<string> Columns, TableBlock Block) Parse(string line, float unitScale)
        {
            var parts = line.Split('|', 5);
            if (parts.Length < 3) throw new ArgumentException(Msg.Get("Extract_TableFormat"));

            string name = parts[0][Prefix.Length..].Trim();
            ValidateName(name);

            var (pages, region) = ExtractFieldFile.ParseLocation(parts[1]);
            var scaled = TextRegion.Parse(region, unitScale);
            var (columns, xs) = ParseColumns(parts[2], unitScale, scaled);

            var keyParts = (parts.Length > 3 ? parts[3] : "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            bool wrap = keyParts.Length > 1 && keyParts[^1].Equals(WrapKeyword, StringComparison.OrdinalIgnoreCase);
            string keyName = string.Join(' ', wrap ? keyParts[..^1] : keyParts);
            int key = keyName.Length == 0 ? 0 : IndexOf(columns, keyName);
            if (key < 0) throw new ArgumentException(Msg.F("Extract_TableKeyUnknown", keyName, string.Join(", ", columns)));

            string pattern = parts.Length > 4 ? parts[4].Trim() : "";
            return (name, columns, new TableBlock(pages, scaled, xs, key, pattern.Length == 0 ? null : ExtractFieldFile.Compile(pattern), wrap));
        }

        private static void ValidateName(string name)
        {
            if (name.Length == 0 || name.Length > MaxNameLength || name.IndexOfAny(BadNameChars) >= 0
                || name.Equals(MainSheet, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(Msg.F("Extract_TableName", name, MaxNameLength, MainSheet));
            }
        }

        private static (List<string> Names, List<float> Xs) ParseColumns(string text, float unitScale, TextRegion region)
        {
            var names = new List<string>();
            var xs = new List<float>();
            foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                int eq = part.IndexOf('=', StringComparison.Ordinal);
                if (eq <= 0 || !float.TryParse(part[(eq + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float x) || !float.IsFinite(x))
                {
                    throw new ArgumentException(Msg.F("Extract_TableColumns", part));
                }

                string name = part[..eq].Trim();
                if (ReservedColumns.Contains(name, StringComparer.OrdinalIgnoreCase)) throw new ArgumentException(Msg.F("Extract_TableReserved", name, string.Join(", ", ReservedColumns)));
                if (IndexOf(names, name) >= 0) throw new ArgumentException(Msg.F("Extract_FieldDuplicate", name));
                names.Add(name);
                xs.Add(x * unitScale);
            }

            if (names.Count == 0) throw new ArgumentException(Msg.F("Extract_TableColumns", text.Trim()));
            const float Tolerance = 0.01f;
            bool ordered = xs[0] >= region.Left - Tolerance && xs[^1] < region.Left + region.Width
                && xs.Zip(xs.Skip(1)).All(p => p.First < p.Second);
            return ordered ? (names, xs) : throw new ArgumentException(Msg.Get("Extract_TableColumnOrder"));
        }

        internal static int IndexOf(IReadOnlyList<string> names, string name)
        {
            for (int i = 0; i < names.Count; i++)
            {
                if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }
    }
}
