using System.Text;
using System.Text.RegularExpressions;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf.Extraction
{
    /// <summary>
    /// One field line of the extract command: text in <see cref="Region"/> on the record pages <see cref="Pages"/>
    /// (1 = first page of the record), optionally filtered by <see cref="Pattern"/>. Several lines may share a name:
    /// they are tried in file order and the first value found wins.
    /// </summary>
    public sealed record ExtractField(string Name, PageSpec Pages, TextRegion Region, Regex? Pattern)
    {
        /// <summary>Name of the regex group that holds the value (otherwise the whole match is used).</summary>
        public const string ValueGroup = TextSplitSettings.ValueGroup;

        /// <summary>
        /// Value from the text read in the region: whitespace collapsed to single spaces, then the first regex
        /// match (group "value" if present). Null when the region is empty or the regex does not match.
        /// </summary>
        public string? Value(string? regionText)
        {
            string text = CollapseWhitespace(regionText);
            if (text.Length == 0) return null;
            if (Pattern is null) return text;

            var match = Pattern.Match(text);
            if (!match.Success) return null;
            var group = match.Groups[ValueGroup];
            string value = (group.Success ? group.Value : match.Value).Trim();
            return value.Length == 0 ? null : value;
        }

        internal static string CollapseWhitespace(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            var sb = new StringBuilder(text.Length);
            bool space = false;
            foreach (char c in text.AsSpan().Trim())
            {
                if (char.IsWhiteSpace(c))
                {
                    space = true;
                    continue;
                }
                if (space) sb.Append(' ');
                sb.Append(c);
                space = false;
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// Everything a field file defines: field lines (possibly several per name) and tables.
    /// <see cref="FieldNames"/> = output columns in order of first appearance; <see cref="FieldIndex"/> maps each line to its column.
    /// </summary>
    public sealed class ExtractDefinition
    {
        public ExtractDefinition(IReadOnlyList<ExtractField> fields, IReadOnlyList<ExtractTable> tables)
        {
            Fields = fields;
            Tables = tables;
            var names = new List<string>();
            var index = new int[fields.Count];
            for (int i = 0; i < fields.Count; i++)
            {
                int column = ExtractTableLine.IndexOf(names, fields[i].Name);
                if (column < 0)
                {
                    column = names.Count;
                    names.Add(fields[i].Name);
                }
                index[i] = column;
            }
            FieldNames = names;
            FieldIndex = index;
        }

        public IReadOnlyList<ExtractField> Fields { get; }
        public IReadOnlyList<ExtractTable> Tables { get; }
        public IReadOnlyList<string> FieldNames { get; }

        /// <summary>FieldIndex[line] = position of that field line's name in <see cref="FieldNames"/>.</summary>
        public IReadOnlyList<int> FieldIndex { get; }
    }

    /// <summary>
    /// Field file of the extract command (UTF-8, one definition per line, '#' = comment):
    /// <list type="bullet">
    /// <item>field: <c>pages:left,top,width,height | Name | regex</c> (regex optional; may contain '|')</item>
    /// <item>table: <c>table Name | pages:left,top,width,height | Col=x, Col=x | keyColumn | key regex</c></item>
    /// </list>
    /// Pages: <see cref="PageSpec"/>. Coordinates are measured from the top-left of the crop box in the unit of --units.
    /// </summary>
    public static class ExtractFieldFile
    {
        /// <summary>Column names the main output always has; field and table names must not reuse them.</summary>
        public static readonly IReadOnlyList<string> ReservedNames = ["file", "record", "start_page", "end_page"];

        public static ExtractDefinition Load(string path, float unitScale)
        {
            if (!File.Exists(path)) throw new FileNotFoundException(Msg.F("Extract_FieldFileMissing", path), path);
            using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return Parse(reader, Path.GetFileName(path), unitScale);
        }

        public static ExtractDefinition Parse(TextReader reader, string sourceName, float unitScale)
        {
            ArgumentNullException.ThrowIfNull(reader);
            var fields = new List<ExtractField>();
            var tables = new List<(string Name, IReadOnlyList<string> Columns, List<TableBlock> Blocks)>();
            int lineNumber = 0;
            while (reader.ReadLine() is { } line)
            {
                lineNumber++;
                string trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith('#')) continue;

                try
                {
                    if (ExtractTableLine.IsTableLine(trimmed)) AddTable(tables, fields, ExtractTableLine.Parse(trimmed, unitScale));
                    else AddField(fields, tables, ParseField(trimmed, unitScale));
                }
                catch (ArgumentException ex)
                {
                    throw new ArgumentException(Msg.F("Extract_FieldLine", sourceName, lineNumber, ex.Message), ex);
                }
            }

            if (fields.Count == 0 && tables.Count == 0) throw new ArgumentException(Msg.F("Extract_FieldFileEmpty", sourceName));
            return new ExtractDefinition(fields, [.. tables.Select(t => new ExtractTable(t.Name, t.Columns, t.Blocks))]);
        }

        private static void AddField(List<ExtractField> fields, List<(string Name, IReadOnlyList<string> Columns, List<TableBlock> Blocks)> tables, ExtractField field)
        {
            CheckReserved(field.Name);
            if (tables.Exists(t => t.Name.Equals(field.Name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ArgumentException(Msg.F("Extract_NameClash", field.Name));
            }
            fields.Add(field);
        }

        private static void AddTable(List<(string Name, IReadOnlyList<string> Columns, List<TableBlock> Blocks)> tables, List<ExtractField> fields,
            (string Name, IReadOnlyList<string> Columns, TableBlock Block) line)
        {
            CheckReserved(line.Name);
            if (fields.Exists(f => f.Name.Equals(line.Name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ArgumentException(Msg.F("Extract_NameClash", line.Name));
            }

            int existing = tables.FindIndex(t => t.Name.Equals(line.Name, StringComparison.OrdinalIgnoreCase));
            if (existing < 0)
            {
                tables.Add((line.Name, line.Columns, [line.Block]));
                return;
            }

            var table = tables[existing];
            if (!table.Columns.SequenceEqual(line.Columns, StringComparer.OrdinalIgnoreCase))
            {
                throw new ArgumentException(Msg.F("Extract_TableBlockColumns", line.Name, string.Join(", ", table.Columns)));
            }
            table.Blocks.Add(line.Block);
        }

        private static void CheckReserved(string name)
        {
            if (ReservedNames.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                throw new ArgumentException(Msg.F("Extract_FieldReserved", name, string.Join(", ", ReservedNames)));
            }
        }

        private static ExtractField ParseField(string line, float unitScale)
        {
            var parts = line.Split('|', 3);
            if (parts.Length < 2) throw new ArgumentException(Msg.Get("Extract_FieldFormat"));

            var (pages, region) = ParseLocation(parts[0]);
            string name = parts[1].Trim();
            if (name.Length == 0) throw new ArgumentException(Msg.Get("Extract_FieldNoName"));

            string pattern = parts.Length > 2 ? parts[2].Trim() : "";
            return new ExtractField(name, pages, TextRegion.Parse(region, unitScale), pattern.Length == 0 ? null : Compile(pattern));
        }

        /// <summary>"pages:left,top,width,height" → page spec + the region text (parsed by the caller with its unit).</summary>
        internal static (PageSpec Pages, string Region) ParseLocation(string text)
        {
            string location = text.Trim();
            int colon = location.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0) throw new ArgumentException(Msg.Get("Extract_FieldFormat"));
            return (PageSpec.Parse(location[..colon]), location[(colon + 1)..]);
        }

        internal static Regex Compile(string pattern)
        {
            try
            {
                return new Regex(pattern, RegexOptions.CultureInvariant, TextSplitSettings.MatchTimeout);
            }
            catch (ArgumentException ex)
            {
                throw new ArgumentException(Msg.F("Extract_BadRegex", pattern, ex.Message), ex);
            }
        }
    }
}
