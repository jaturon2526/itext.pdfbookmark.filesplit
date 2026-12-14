using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using itext.pdfbookmark.filesplit.IO;
using itext.pdfbookmark.filesplit.Localization;
using MiniExcelLibs;

namespace itext.pdfbookmark.filesplit.Pdf.Extraction
{
    public enum ExtractFormat
    {
        Json,
        Csv,
        Xlsx,
        Txt,
    }

    /// <summary>
    /// Writes extract records: the main table (file, record, start_page, end_page, fields) plus one child table per
    /// table definition (file, record, page, row, columns). JSON nests the child rows in each record; Excel uses one
    /// sheet per table; CSV/TXT write one extra file per table ("result.Installments.csv").
    /// Every file is written to a temp file first and moved into place, so a failed run leaves no half-written output.
    /// </summary>
    public static class ExtractWriters
    {
        /// <summary>Name used when --output-path is a folder.</summary>
        public const string DefaultFileName = "extract";

        private static readonly JsonWriterOptions JsonOptions = new()
        {
            Indented = true,
            Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        };

        /// <summary>UTF-8 with BOM: Excel opens Thai CSV/TXT correctly only with the BOM.</summary>
        private static readonly UTF8Encoding Utf8Bom = new(encoderShouldEmitUTF8Identifier: true);

        public static string Extension(ExtractFormat format) => format switch
        {
            ExtractFormat.Json => ".json",
            ExtractFormat.Csv => ".csv",
            ExtractFormat.Xlsx => ".xlsx",
            _ => ".txt",
        };

        /// <summary>"csv,xlsx" → formats (duplicates removed); "excel" = xlsx, "text"/"tsv" = txt.</summary>
        public static List<ExtractFormat> ParseFormats(string text)
        {
            var formats = new List<ExtractFormat>();
            foreach (var part in text.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var format = part.ToLowerInvariant() switch
                {
                    "json" => ExtractFormat.Json,
                    "csv" => ExtractFormat.Csv,
                    "xlsx" or "excel" => ExtractFormat.Xlsx,
                    "txt" or "text" or "tsv" => ExtractFormat.Txt,
                    var other => throw new ArgumentException(Msg.F("Extract_BadFormat", other)),
                };
                if (!formats.Contains(format)) formats.Add(format);
            }
            return formats.Count > 0 ? formats : throw new ArgumentException(Msg.F("Extract_BadFormat", text));
        }

        /// <summary>
        /// Output files: --format decides the formats (one file per format, same base name);
        /// without --format the extension of --output-path decides. A folder gets "extract.&lt;ext&gt;".
        /// </summary>
        public static List<(ExtractFormat Format, string Path)> ResolveOutputs(string output, string? formatText)
        {
            string basePath = FileUtil.LooksLikeFolder(output) ? Path.Combine(output, DefaultFileName) : output;
            ExtractFormat? fromExtension = Path.GetExtension(basePath).ToLowerInvariant() switch
            {
                ".json" => ExtractFormat.Json,
                ".csv" => ExtractFormat.Csv,
                ".xlsx" => ExtractFormat.Xlsx,
                ".txt" or ".tsv" => ExtractFormat.Txt,
                _ => null,
            };

            List<ExtractFormat> formats;
            if (!string.IsNullOrWhiteSpace(formatText)) formats = ParseFormats(formatText);
            else if (fromExtension is { } single) formats = [single];
            else throw new ArgumentException(Msg.F("Extract_NeedFormat", output));

            string stem = fromExtension is null ? basePath : Path.ChangeExtension(basePath, null);
            return [.. formats.Select(f => (f, stem + Extension(f)))];
        }

        /// <summary>CSV/TXT file of a child table: "result.csv" + "Installments" → "result.Installments.csv".</summary>
        public static string ChildPath(string mainPath, string tableName) =>
            Path.ChangeExtension(mainPath, null) + "." + tableName + Path.GetExtension(mainPath);

        /// <summary>Writes the main file (and the child table files for CSV/TXT); returns every path written.</summary>
        public static List<string> Write(string path, ExtractFormat format, ExtractDefinition definition, IReadOnlyList<ExtractRecord> records)
        {
            ArgumentNullException.ThrowIfNull(definition);
            ArgumentNullException.ThrowIfNull(records);
            var written = new List<string>();
            switch (format)
            {
                case ExtractFormat.Json:
                    WriteAtomic(path, temp => WriteJson(temp, definition, records));
                    written.Add(path);
                    break;
                case ExtractFormat.Xlsx:
                    WriteAtomic(path, temp => WriteXlsx(temp, definition, records));
                    written.Add(path);
                    break;
                default:
                    char separator = format == ExtractFormat.Csv ? ',' : '\t';
                    WriteAtomic(path, temp => WriteDelimited(temp, separator, MainHeader(definition), records.Select(MainCells)));
                    written.Add(path);
                    for (int t = 0; t < definition.Tables.Count; t++)
                    {
                        var table = definition.Tables[t];
                        string child = ChildPath(path, table.Name);
                        int index = t;
                        WriteAtomic(child, temp => WriteDelimited(temp, separator, ChildHeader(table), ChildRows(records, index).Select(ChildCells)));
                        written.Add(child);
                    }
                    break;
            }
            return written;
        }

        private static void WriteAtomic(string path, Action<string> write)
        {
            FileUtil.EnsureParentFolder(path);
            string temp = path + ".tmp-" + Guid.NewGuid().ToString("N") + Path.GetExtension(path);
            try
            {
                write(temp);
                File.Move(temp, path, overwrite: true);
            }
            finally
            {
                FileUtil.TryDelete(temp);   // success = already moved (no-op)
            }
        }

        private static List<string> MainHeader(ExtractDefinition definition) => [.. ExtractFieldFile.ReservedNames.Concat(definition.FieldNames)];

        private static List<string> ChildHeader(ExtractTable table) => [.. ExtractTableLine.ReservedColumns.Concat(table.Columns)];

        private static IEnumerable<object?> MainCells(ExtractRecord r) =>
            new object?[] { Path.GetFileName(r.File), r.Record, r.StartPage, r.EndPage }.Concat(r.Values);

        private static IEnumerable<(ExtractRecord Record, int Number, TableRow Row)> ChildRows(IReadOnlyList<ExtractRecord> records, int table) =>
            records.Where(r => table < r.Tables.Count).SelectMany(r => r.Tables[table].Select((row, i) => (r, i + 1, row)));

        private static IEnumerable<object?> ChildCells((ExtractRecord Record, int Number, TableRow Row) c) =>
            new object?[] { Path.GetFileName(c.Record.File), c.Record.Record, c.Row.Page, c.Number }.Concat(c.Row.Cells);

        private static void WriteJson(string path, ExtractDefinition definition, IReadOnlyList<ExtractRecord> records)
        {
            using var stream = File.Create(path);
            using var json = new Utf8JsonWriter(stream, JsonOptions);
            json.WriteStartArray();
            foreach (var r in records)
            {
                json.WriteStartObject();
                json.WriteString("file", Path.GetFileName(r.File));
                json.WriteNumber("record", r.Record);
                json.WriteNumber("start_page", r.StartPage);
                json.WriteNumber("end_page", r.EndPage);
                for (int i = 0; i < definition.FieldNames.Count; i++) WriteValue(json, definition.FieldNames[i], r.Values[i]);
                for (int t = 0; t < definition.Tables.Count; t++)
                {
                    var table = definition.Tables[t];
                    json.WriteStartArray(table.Name);
                    var rows = t < r.Tables.Count ? r.Tables[t] : [];
                    for (int i = 0; i < rows.Count; i++)
                    {
                        json.WriteStartObject();
                        json.WriteNumber("page", rows[i].Page);
                        json.WriteNumber("row", i + 1);
                        for (int c = 0; c < table.Columns.Count; c++) WriteValue(json, table.Columns[c], rows[i].Cells[c]);
                        json.WriteEndObject();
                    }
                    json.WriteEndArray();
                }
                json.WriteEndObject();
            }
            json.WriteEndArray();
        }

        private static void WriteValue(Utf8JsonWriter json, string name, string? value)
        {
            if (value is null) json.WriteNull(name);
            else json.WriteString(name, value);
        }

        private static void WriteDelimited(string path, char separator, IReadOnlyList<string> header, IEnumerable<IEnumerable<object?>> rows)
        {
            using var writer = new StreamWriter(path, append: false, Utf8Bom);
            writer.WriteLine(string.Join(separator, header.Select(h => Cell(h, separator))));
            var line = new StringBuilder();
            foreach (var row in rows)
            {
                line.Clear();
                bool first = true;
                foreach (var value in row)
                {
                    if (!first) line.Append(separator);
                    first = false;
                    line.Append(value is int number ? number.ToString(CultureInfo.InvariantCulture) : Cell(value as string, separator));
                }
                writer.WriteLine(line);
            }
        }

        /// <summary>
        /// One CSV/TXT cell: formula-looking text gets a leading ' (OWASP CSV injection), then
        /// CSV quoting (comma, quote, line break) or, for TXT, tabs/line breaks become spaces.
        /// </summary>
        internal static string Cell(string? value, char separator)
        {
            if (string.IsNullOrEmpty(value)) return "";
            string text = NeutralizeFormula(value);
            if (separator == '\t') return text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
            return text.AsSpan().IndexOfAny([separator, '"', '\r', '\n']) >= 0
                ? "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
                : text;
        }

        /// <summary>Values starting with = + @ tab CR (or - not followed by a number) would run as a formula in Excel.</summary>
        internal static string NeutralizeFormula(string value)
        {
            char first = value[0];
            bool risky = first is '=' or '+' or '@' or '\t' or '\r'
                || (first == '-' && !decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out _));
            return risky ? "'" + value : value;
        }

        private static void WriteXlsx(string path, ExtractDefinition definition, IReadOnlyList<ExtractRecord> records)
        {
            var sheets = new Dictionary<string, object>
            {
                [ExtractTableLine.MainSheet] = Sheet(MainHeader(definition), records.Select(MainCells)),
            };
            for (int t = 0; t < definition.Tables.Count; t++)
            {
                sheets[definition.Tables[t].Name] = Sheet(ChildHeader(definition.Tables[t]), ChildRows(records, t).Select(ChildCells));
            }
            MiniExcel.SaveAs(path, sheets, overwriteFile: true);
        }

        /// <summary>Rows as dictionaries (header = keys); no rows = one empty row so MiniExcel still writes the header.</summary>
        private static List<Dictionary<string, object?>> Sheet(IReadOnlyList<string> header, IEnumerable<IEnumerable<object?>> rows)
        {
            var result = rows.Select(row =>
            {
                var dict = new Dictionary<string, object?>(header.Count);
                int i = 0;
                foreach (var value in row) dict[header[i++]] = value;
                return dict;
            }).ToList();
            if (result.Count == 0) result.Add(header.ToDictionary(h => h, _ => (object?)null));
            return result;
        }
    }
}
