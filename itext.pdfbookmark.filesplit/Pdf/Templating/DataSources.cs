using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.Json;
using itext.pdfbookmark.filesplit.Logging;
using MiniExcelLibs;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf.Templating
{
    /// <summary>1 record = ข้อมูลของเอกสาร 1 ฉบับ (key ไม่สนตัวพิมพ์)</summary>
    public sealed class DataRecord : Dictionary<string, object?>
    {
        public DataRecord() : base(StringComparer.OrdinalIgnoreCase) { }
    }

    /// <summary>
    /// สร้างแหล่งข้อมูลตามนามสกุลไฟล์:
    ///   .json  = array ของเอกสาร (หรือ object เดียว)  — อ่านแบบ stream
    ///   .jsonl / .ndjson = 1 บรรทัด = 1 เอกสาร        — อ่านแบบ stream
    ///   .csv / .txt / .tsv                           — master + detail (ไฟล์แยก) เชื่อมด้วย key
    ///   .xlsx / .xlsm  (ระบุ sheet ด้วย path#Sheet)  — master + detail (sheet แยก) เชื่อมด้วย key
    /// </summary>
    public static class RecordSourceFactory
    {
        public static IEnumerable<DataRecord> Open(
            string dataSpec,
            string? detailSpec,
            string? key,
            bool sortedByKey,
            IReadOnlyDictionary<string, string> columnTypes)
        {
            var (path, _) = SplitSpec(dataSpec);
            string ext = Path.GetExtension(path).ToLowerInvariant();

            if (ext is ".json" or ".jsonl" or ".ndjson")
            {
                if (!string.IsNullOrWhiteSpace(detailSpec))
                {
                    throw new ArgumentException(Msg.Get("Data_JsonNoDetail"));
                }
                return JsonRecords.Read(path, ext != ".json", columnTypes);
            }

            var details = ParseDetails(detailSpec);
            if (details.Count > 0 && string.IsNullOrWhiteSpace(key))
            {
                throw new ArgumentException(Msg.Get("Data_DetailNeedsKey"));
            }
            return MasterDetail.Read(dataSpec, details, key, sortedByKey, columnTypes);
        }

        /// <summary>"transactions=D:\t.csv;fees=D:\book.xlsx#Fees"</summary>
        private static List<(string Name, string Spec)> ParseDetails(string? spec)
        {
            var list = new List<(string, string)>();
            if (string.IsNullOrWhiteSpace(spec)) return list;

            foreach (string part in spec.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                int eq = part.IndexOf('=', StringComparison.Ordinal);
                if (eq <= 0 || eq == part.Length - 1)
                {
                    throw new ArgumentException(Msg.F("Data_DetailFormat", part));
                }
                list.Add((part[..eq].Trim(), part[(eq + 1)..].Trim().Trim('"')));
            }
            return list;
        }

        /// <summary>"D:\book.xlsx#Sheet1" → (path, sheet)</summary>
        internal static (string Path, string? Sheet) SplitSpec(string spec)
        {
            int hash = spec.LastIndexOf('#');
            if (hash > 0 && hash < spec.Length - 1 && !spec[(hash + 1)..].Contains('\\', StringComparison.Ordinal) && !spec[(hash + 1)..].Contains('/', StringComparison.Ordinal))
            {
                return (spec[..hash], spec[(hash + 1)..]);
            }
            return (spec, null);
        }
    }

    // ====================================================================== tables (CSV / Excel)

    internal static class TableReader
    {
        public static IEnumerable<DataRecord> Read(string spec, IReadOnlyDictionary<string, string> columnTypes)
        {
            var (path, sheet) = RecordSourceFactory.SplitSpec(spec);
            if (!File.Exists(path)) throw new FileNotFoundException(Msg.F("Data_FileMissing", path), path);

            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext is ".xlsx" or ".xlsm"
                ? ReadExcel(path, sheet, columnTypes)
                : ReadCsv(path, columnTypes);
        }

        private static IEnumerable<DataRecord> ReadExcel(string path, string? sheet, IReadOnlyDictionary<string, string> columnTypes)
        {
            // MiniExcel อ่านแบบ stream ไม่โหลดทั้งไฟล์ (แถวแรก = header)
            foreach (var row in MiniExcel.Query(path, useHeaderRow: true, sheetName: sheet).Cast<IDictionary<string, object?>>())
            {
                var record = new DataRecord();
                bool hasValue = false;
                foreach (var (column, raw) in row)
                {
                    object? value = raw is string s ? ValueConverter.FromText(s, column, columnTypes) : ValueConverter.Normalize(raw, column, columnTypes);
                    if (value != null && !(value is string str && str.Length == 0)) hasValue = true;
                    record[column] = value;
                }
                if (hasValue) yield return record;   // ข้ามแถวว่างท้าย sheet
            }
        }

        private static IEnumerable<DataRecord> ReadCsv(string path, IReadOnlyDictionary<string, string> columnTypes)
        {
            char delimiter = DetectDelimiter(path);
            using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 1 << 16);

            List<string>? header = null;
            foreach (var fields in CsvParser.ReadRows(reader, delimiter))
            {
                if (header == null)
                {
                    header = fields.Select(f => f.Trim()).ToList();
                    var dup = header.GroupBy(h => h, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
                    if (dup != null) throw new InvalidDataException(Msg.F("Data_DuplicateColumn", Path.GetFileName(path), dup.Key));
                    continue;
                }

                var record = new DataRecord();
                for (int i = 0; i < header.Count; i++)
                {
                    string raw = i < fields.Count ? fields[i] : "";
                    record[header[i]] = ValueConverter.FromText(raw, header[i], columnTypes);
                }
                yield return record;
            }
        }

        private static char DetectDelimiter(string path)
        {
            using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            string line = reader.ReadLine() ?? "";
            char[] candidates = [',', '\t', ';', '|'];
            return candidates.OrderByDescending(c => line.Count(ch => ch == c)).First();
        }
    }

    /// <summary>CSV parser แบบ stream: รองรับ "..." , "" และขึ้นบรรทัดใหม่ภายใน "..." (เช่น ที่อยู่หลายบรรทัด)</summary>
    internal static class CsvParser
    {
        public static IEnumerable<List<string>> ReadRows(TextReader reader, char delimiter)
        {
            var state = new CsvState(reader, delimiter);
            int c;
            while ((c = reader.Read()) != -1)
            {
                if (state.Accept((char)c) is { } row) yield return row;
            }
            if (state.Finish() is { } last) yield return last;
        }

        /// <summary>สถานะระหว่างอ่าน 1 แถว — แยกออกมาเพื่อให้แต่ละกรณีของตัวอักษรอ่านง่าย</summary>
        private sealed class CsvState
        {
            private readonly TextReader _reader;
            private readonly char _delimiter;
            private readonly StringBuilder _field = new();
            private List<string> _row = new();
            private bool _inQuotes;
            private bool _fieldStarted;

            public CsvState(TextReader reader, char delimiter)
            {
                _reader = reader;
                _delimiter = delimiter;
            }

            /// <summary>รับตัวอักษร 1 ตัว — คืนแถวที่ครบแล้ว (ถ้ามี)</summary>
            public List<string>? Accept(char ch)
            {
                if (_inQuotes)
                {
                    AcceptQuoted(ch);
                    return null;
                }
                if (ch == '"' && !_fieldStarted)
                {
                    _inQuotes = true;
                    _fieldStarted = true;
                    return null;
                }
                if (ch == _delimiter)
                {
                    EndField();
                    return null;
                }
                if (ch == '\r' || ch == '\n')
                {
                    if (ch == '\r' && _reader.Peek() == '\n') _reader.Read();
                    return EndRow();
                }

                _field.Append(ch);
                if (!char.IsWhiteSpace(ch)) _fieldStarted = true;
                return null;
            }

            /// <summary>จบไฟล์ — คืนแถวสุดท้ายที่ไม่มีขึ้นบรรทัดใหม่ปิดท้าย (ถ้ามี)</summary>
            public List<string>? Finish() =>
                _field.Length > 0 || _row.Count > 0 ? EndRow() : null;

            private void AcceptQuoted(char ch)
            {
                if (ch != '"')
                {
                    _field.Append(ch);
                }
                else if (_reader.Peek() == '"')
                {
                    _reader.Read();
                    _field.Append('"');
                }
                else
                {
                    _inQuotes = false;
                }
            }

            private void EndField()
            {
                _row.Add(_field.ToString());
                _field.Clear();
                _fieldStarted = false;
            }

            private List<string>? EndRow()
            {
                EndField();
                var row = _row;
                _row = new List<string>();
                bool blankLine = row.Count == 1 && row[0].Length == 0;   // ข้ามบรรทัดว่าง
                return blankLine ? null : row;
            }
        }
    }

    // ====================================================================== master + detail

    internal static class MasterDetail
    {
        public static IEnumerable<DataRecord> Read(
            string masterSpec,
            List<(string Name, string Spec)> details,
            string? key,
            bool sorted,
            IReadOnlyDictionary<string, string> columnTypes)
        {
            var master = TableReader.Read(masterSpec, columnTypes);
            if (details.Count == 0) return master;

            return sorted
                ? JoinSorted(master, details, key!, columnTypes)
                : JoinInMemory(master, details, key!, columnTypes);
        }

        /// <summary>โหลด detail ทั้งหมดเข้าหน่วยความจำแล้วจับคู่ (ไฟล์ไม่ต้องเรียง แต่ใช้ RAM ตามขนาด detail)</summary>
        private static IEnumerable<DataRecord> JoinInMemory(
            IEnumerable<DataRecord> master,
            List<(string Name, string Spec)> details,
            string key,
            IReadOnlyDictionary<string, string> columnTypes)
        {
            var lookups = new List<(string Name, Dictionary<string, List<DataRecord>> Rows)>();
            foreach (var (name, spec) in details)
            {
                var groups = new Dictionary<string, List<DataRecord>>(StringComparer.Ordinal);
                int count = 0;
                foreach (var row in TableReader.Read(spec, columnTypes))
                {
                    string k = KeyOf(row, key, spec);
                    if (!groups.TryGetValue(k, out var list)) groups[k] = list = new List<DataRecord>();
                    list.Add(row);
                    count++;
                }
                AppLog.Info(Msg.F("Data_DetailLoaded", name, count, groups.Count));
                lookups.Add((name, groups));
            }

            foreach (var record in master)
            {
                string k = KeyOf(record, key, "master");
                foreach (var (name, rows) in lookups)
                {
                    record[name] = rows.Remove(k, out var list) ? list : new List<DataRecord>();
                }
                yield return record;
            }

            foreach (var (name, rows) in lookups.Where(l => l.Rows.Count > 0))
            {
                AppLog.Warn(Msg.F("Data_DetailUnusedKeys", name, rows.Count));
            }
        }

        /// <summary>
        /// master และ detail เรียงตาม key (ordinal) เหมือนกัน → อ่านพร้อมกันแบบ stream ใช้ RAM น้อย
        /// เหมาะกับข้อมูลหลายล้านแถว
        /// </summary>
        private static IEnumerable<DataRecord> JoinSorted(
            IEnumerable<DataRecord> master,
            List<(string Name, string Spec)> details,
            string key,
            IReadOnlyDictionary<string, string> columnTypes)
        {
            var cursors = details
                .Select(d => new DetailCursor(d.Name, d.Spec, TableReader.Read(d.Spec, columnTypes).GetEnumerator(), key))
                .ToList();

            try
            {
                string? previous = null;
                foreach (var record in master)
                {
                    string k = KeyOf(record, key, "master");
                    if (previous != null && string.CompareOrdinal(k, previous) < 0)
                    {
                        throw new InvalidDataException(Msg.F("Data_MasterNotSorted", key, previous, k));
                    }
                    previous = k;

                    foreach (var cursor in cursors)
                    {
                        record[cursor.Name] = cursor.Take(k);
                    }
                    yield return record;
                }

                foreach (var cursor in cursors)
                {
                    cursor.Finish();
                }
            }
            finally
            {
                foreach (var cursor in cursors) cursor.Dispose();
            }
        }

        private sealed class DetailCursor : IDisposable
        {
            private readonly IEnumerator<DataRecord> _rows;
            private readonly string _key;
            private readonly string _spec;
            private DataRecord? _current;
            private string? _currentKey;
            private string? _lastKey;
            private int _orphans;

            public DetailCursor(string name, string spec, IEnumerator<DataRecord> rows, string key)
            {
                Name = name;
                _spec = spec;
                _rows = rows;
                _key = key;
                Advance();
            }

            public string Name { get; }

            public List<DataRecord> Take(string key)
            {
                var result = new List<DataRecord>();
                // ข้ามแถวที่ key น้อยกว่า (ไม่มีใน master)
                while (_current != null && string.CompareOrdinal(_currentKey, key) < 0)
                {
                    _orphans++;
                    Advance();
                }
                while (_current != null && _currentKey == key)
                {
                    result.Add(_current);
                    Advance();
                }
                return result;
            }

            public void Finish()
            {
                while (_current != null) { _orphans++; Advance(); }
                if (_orphans > 0) AppLog.Warn(Msg.F("Data_DetailOrphans", Name, _orphans));
            }

            private void Advance()
            {
                if (_rows.MoveNext())
                {
                    _current = _rows.Current;
                    _currentKey = KeyOf(_current, _key, _spec);
                    if (_lastKey != null && string.CompareOrdinal(_currentKey, _lastKey) < 0)
                    {
                        throw new InvalidDataException(Msg.F("Data_DetailNotSorted", Name, _key, _lastKey, _currentKey));
                    }
                    _lastKey = _currentKey;
                }
                else
                {
                    _current = null;
                    _currentKey = null;
                }
            }

            public void Dispose() => _rows.Dispose();
        }

        private static string KeyOf(DataRecord row, string key, string source)
        {
            if (!row.TryGetValue(key, out var value))
            {
                throw new InvalidDataException(Msg.F("Data_KeyColumnMissing", key, source));
            }
            return ValueConverter.KeyString(value);
        }
    }

    // ====================================================================== JSON

    internal static class JsonRecords
    {
        public static IEnumerable<DataRecord> Read(string path, bool jsonLines, IReadOnlyDictionary<string, string> columnTypes)
        {
            if (!File.Exists(path)) throw new FileNotFoundException(Msg.F("Data_FileMissing", path), path);
            return jsonLines ? ReadLines(path, columnTypes) : ReadDocument(path, columnTypes);
        }

        private static IEnumerable<DataRecord> ReadLines(string path, IReadOnlyDictionary<string, string> columnTypes)
        {
            using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 1 << 16);
            string? line;
            int lineNumber = 0;
            while ((line = reader.ReadLine()) != null)
            {
                lineNumber++;
                if (string.IsNullOrWhiteSpace(line)) continue;

                DataRecord record;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    record = ToRecord(doc.RootElement, columnTypes)
                             ?? throw new InvalidDataException(Msg.Get("Data_JsonObjectRequired"));
                }
                catch (JsonException ex)
                {
                    throw new InvalidDataException(Msg.F("Data_JsonLineError", Path.GetFileName(path), lineNumber, ex.Message), ex);
                }
                yield return record;
            }
        }

        private static IEnumerable<DataRecord> ReadDocument(string path, IReadOnlyDictionary<string, string> columnTypes)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);

            // ดู byte แรกที่ไม่ใช่ช่องว่าง: '[' = array (stream ทีละ element), '{' = เอกสารเดียว
            int first;
            do { first = stream.ReadByte(); } while (first is ' ' or '\t' or '\r' or '\n' or 0xEF or 0xBB or 0xBF);
            stream.Position = 0;

            if (first == '{')
            {
                using var doc = JsonDocument.Parse(stream);
                yield return ToRecord(doc.RootElement, columnTypes)!;
                yield break;
            }

            foreach (var element in JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(stream).ToBlockingEnumerable())
            {
                var record = ToRecord(element, columnTypes);
                if (record != null) yield return record;
            }
        }

        private static DataRecord? ToRecord(JsonElement element, IReadOnlyDictionary<string, string> columnTypes) =>
            ToValue(element, null, columnTypes) as DataRecord;

        private static object? ToValue(JsonElement e, string? name, IReadOnlyDictionary<string, string> columnTypes)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    var record = new DataRecord();
                    foreach (var p in e.EnumerateObject()) record[p.Name] = ToValue(p.Value, p.Name, columnTypes);
                    return record;
                case JsonValueKind.Array:
                    var list = new List<object?>(e.GetArrayLength());
                    foreach (var item in e.EnumerateArray()) list.Add(ToValue(item, name, columnTypes));
                    return list;
                case JsonValueKind.String:
                    return name != null && columnTypes.ContainsKey(name)
                        ? ValueConverter.FromText(e.GetString() ?? "", name, columnTypes)
                        : e.GetString();
                case JsonValueKind.Number:
                    if (e.TryGetInt64(out long l)) return l;
                    if (e.TryGetDecimal(out decimal d)) return d;
                    return e.GetDouble();
                case JsonValueKind.True:
                    return true;
                case JsonValueKind.False:
                    return false;
                default:
                    return null;
            }
        }
    }

    // ====================================================================== value conversion

    internal static class ValueConverter
    {
        private static readonly string[] DateFormats =
        [
            "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ssK",
            "dd/MM/yyyy", "dd/MM/yyyy HH:mm", "dd/MM/yyyy HH:mm:ss", "d/M/yyyy",
        ];

        public static object? FromText(string raw, string column, IReadOnlyDictionary<string, string> columnTypes)
        {
            if (!columnTypes.TryGetValue(column, out var type)) return raw;

            string s = raw.Trim();
            if (s.Length == 0) return null;

            switch (type.ToLowerInvariant())
            {
                case "decimal" or "number" or "money":
                    return decimal.TryParse(s.Replace(",", "", StringComparison.Ordinal), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : raw;
                case "int" or "integer" or "long":
                    return long.TryParse(s.Replace(",", "", StringComparison.Ordinal), NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l : raw;
                case "date" or "datetime":
                    return ParseDate(s) ?? (object)raw;
                case "bool" or "boolean":
                    return s.ToLowerInvariant() switch
                    {
                        "true" or "1" or "y" or "yes" => true,
                        "false" or "0" or "n" or "no" => false,
                        _ => raw,
                    };
                default:
                    return raw;
            }
        }

        /// <summary>รูปแบบที่รู้จักก่อน แล้วค่อยลองแบบทั่วไป — แปลงไม่ได้คืน null</summary>
        private static DateTime? ParseDate(string s)
        {
            if (DateTime.TryParseExact(s, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var exact)) return exact;
            return DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var general) ? general : null;
        }

        /// <summary>ค่าจาก Excel (double, DateTime, ...) → แปลงตาม columnTypes ถ้ามี</summary>
        public static object? Normalize(object? value, string column, IReadOnlyDictionary<string, string> columnTypes)
        {
            if (value == null || !columnTypes.TryGetValue(column, out var type)) return value;
            return type.ToLowerInvariant() switch
            {
                "decimal" or "number" or "money" when value is double dbl => (decimal)dbl,
                "int" or "integer" or "long" when value is double dbl => (long)Math.Round(dbl),
                "string" or "text" => KeyString(value),
                _ => value,
            };
        }

        public static string KeyString(object? value) => value switch
        {
            null => "",
            string s => s.Trim(),
            // ค่าจาก Excel เป็น double เสมอ: 12345.0 → "12345" (เลขบัญชี/รหัส) — ตรวจด้วย double.IsInteger แทนการเทียบ == ตรงๆ (S1244)
            double d when Math.Abs(d) < 1e15 && double.IsInteger(d) => ((long)d).ToString(CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "",
        };

        public static decimal ToDecimal(object? value) => value switch
        {
            null => 0m,
            decimal d => d,
            long l => l,
            int i => i,
            double dbl => (decimal)dbl,
            float f => (decimal)f,
            string s when decimal.TryParse(s.Replace(",", "", StringComparison.Ordinal), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) => d,
            _ => 0m,
        };

        public static bool IsEmptyList(object? value) => value switch
        {
            null => true,
            string => false,
            ICollection c => c.Count == 0,
            IEnumerable e => !e.Cast<object?>().Any(),   // Any() dispose enumerator ให้เอง
            _ => false,
        };
    }
}
