using System.Diagnostics;
using System.Globalization;
using System.Text;
using itext.pdfbookmark.filesplit.IO;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf
{
    /// <summary>
    /// Index file = รายการไฟล์ที่ต้องสร้าง แทนการอ่าน bookmark
    ///
    ///   file1.pdf, 1, 3
    ///   file2.pdf, 4, 5
    ///
    /// - ตัวคั่น: , ; | หรือ tab (ตรวจจากบรรทัดแรก), รองรับค่าที่อยู่ใน "..." (เช่นชื่อไฟล์มี comma)
    /// - header ไม่บังคับ: ถ้ามี จะหา column ชื่อ FileName / StartPage / EndPage (ไม่สนตัวพิมพ์)
    ///   จึงใช้ไฟล์ split-failed-*.csv หรือไฟล์จาก --export-index เป็น index ได้ทันที
    /// - บรรทัดว่างและบรรทัดที่ขึ้นต้นด้วย # ถูกข้าม
    /// - เลขหน้าเริ่มที่ 1 และรวมหน้าสุดท้าย (1,3 = หน้า 1-3)
    /// </summary>
    internal static class SplitIndexFile
    {
        private const int MaxErrorsShown = 20;

        /// <summary>ชื่อ column ใน header (ตัดช่องว่าง/_ และเป็นตัวพิมพ์เล็กแล้ว) → ตำแหน่งในแถว</summary>
        private static readonly Dictionary<string, Column> HeaderNames = new(StringComparer.Ordinal)
        {
            ["filename"] = Column.File, ["file"] = Column.File, ["name"] = Column.File, ["outputfile"] = Column.File,
            ["startpage"] = Column.Start, ["start"] = Column.Start, ["from"] = Column.Start, ["pagefrom"] = Column.Start,
            ["endpage"] = Column.End, ["end"] = Column.End, ["to"] = Column.End, ["pageto"] = Column.End,
        };

        private enum Column { File = 0, Start = 1, End = 2 }

        /// <summary>ตำแหน่ง column ของ filename / start page / end page</summary>
        private readonly record struct IndexColumns(int File, int Start, int End)
        {
            public static readonly IndexColumns Default = new(0, 1, 2);
            public int Needed => Math.Max(File, Math.Max(Start, End)) + 1;
        }

        public static SplitPlan Read(string indexFile, int totalPages, Stopwatch stopwatch)
        {
            if (!File.Exists(indexFile))
            {
                throw new FileNotFoundException(Msg.F("Index_NotFound", indexFile), indexFile);
            }

            var parser = new RowParser(totalPages);
            using (var reader = new StreamReader(indexFile, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 1 << 16))
            {
                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    parser.Add(line);
                }
            }
            parser.ThrowIfInvalid();

            // ตั้งชื่อตามลำดับในไฟล์ (แถวแรกได้ชื่อจริง แถวถัดไปที่ซ้ำได้ _2, _3)
            var rows = parser.Rows;
            var names = new SplitFileNames(rows.Count);
            var jobs = rows.Select(r => new SplitJob(r.Row, r.FileName, names.Next(r.FileName, r.Row), r.Start, r.End)).ToList();

            // เรียงตามหน้าเพื่อให้งานย่อยแต่ละก้อนใช้หน้าที่อยู่ใกล้กัน (OrderBy เป็น stable sort)
            jobs = jobs.OrderBy(j => j.StartPage).ThenBy(j => j.Index).ToList();

            return new SplitPlan(totalPages, rows.Count, jobs, 0, names.RenamedCount, stopwatch.Elapsed);
        }

        /// <summary>อ่าน index ทีละบรรทัด: ตรวจตัวคั่น/header จากบรรทัดแรก และสะสม error ทั้งไฟล์ก่อนแจ้งครั้งเดียว</summary>
        private sealed class RowParser
        {
            private readonly int _totalPages;
            private readonly List<string> _errors = new();
            private char _delimiter;
            private IndexColumns _columns = IndexColumns.Default;
            private bool _firstDataLine = true;
            private int _lineNumber;
            private int _errorCount;

            public RowParser(int totalPages) => _totalPages = totalPages;

            public List<(int Row, string FileName, int Start, int End)> Rows { get; } = new();

            public void Add(string line)
            {
                _lineNumber++;
                if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#')) return;

                if (_delimiter == '\0') _delimiter = DetectDelimiter(line);
                var fields = ParseLine(line, _delimiter);

                if (_firstDataLine)
                {
                    _firstDataLine = false;
                    if (TryReadHeader(fields, ref _columns)) return;
                }

                string? error = Validate(fields);
                if (error != null)
                {
                    AddError(error);
                }
            }

            public void ThrowIfInvalid()
            {
                if (_errorCount == 0) return;

                var message = new StringBuilder(Msg.F("Index_Invalid", _errorCount));
                foreach (var e in _errors) message.AppendLine().Append("  ").Append(e);
                if (_errorCount > _errors.Count) message.AppendLine().Append(Msg.F("Index_MoreLines", _errorCount - _errors.Count));
                throw new InvalidDataException(message.ToString());
            }

            /// <summary>ตรวจ 1 แถวข้อมูล — ถูกต้องจะเพิ่มลง <see cref="Rows"/> และคืน null, ไม่ถูกต้องคืนข้อความ error</summary>
            private string? Validate(List<string> fields)
            {
                int needed = _columns.Needed;
                if (fields.Count < needed) return Msg.F("Index_TooFewFields", needed);

                string fileName = fields[_columns.File].Trim();
                if (fileName.Length == 0) return Msg.Get("Index_NoFileName");

                if (!int.TryParse(fields[_columns.Start].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int start)
                    || !int.TryParse(fields[_columns.End].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int end))
                {
                    return Msg.F("Index_PageNotNumber", fields[_columns.Start], fields[_columns.End]);
                }
                if (start < 1 || end < start || end > _totalPages)
                {
                    return Msg.F("Index_BadRange", start, end, _totalPages);
                }

                Rows.Add((Rows.Count + 1, fileName, start, end));
                return null;
            }

            private void AddError(string message)
            {
                _errorCount++;
                if (_errors.Count < MaxErrorsShown) _errors.Add(Msg.F("Index_LineError", _lineNumber, message));
            }

            /// <summary>
            /// แถวแรกเป็น header หรือไม่ — ถ้าใช่และหา column ครบ จะอัปเดต <paramref name="columns"/>
            /// (ถ้าจับชื่อ column ไม่ได้ ใช้ลำดับ 1,2,3 ตามเดิม)
            /// </summary>
            private static bool TryReadHeader(List<string> fields, ref IndexColumns columns)
            {
                // เป็นข้อมูล (ไม่ใช่ header) ถ้าช่องที่ 2 และ 3 เป็นตัวเลข หรือมีไม่ถึง 3 ช่อง (ให้ไปแจ้ง error ตามปกติ)
                if (fields.Count < 3 || (IsInteger(fields[1]) && IsInteger(fields[2])))
                {
                    return false;
                }

                int[] found = [-1, -1, -1];
                for (int i = 0; i < fields.Count; i++)
                {
                    string name = fields[i].Trim().Replace(" ", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal).ToLowerInvariant();
                    if (HeaderNames.TryGetValue(name, out var column) && found[(int)column] < 0)
                    {
                        found[(int)column] = i;
                    }
                }

                if (found.All(index => index >= 0))
                {
                    columns = new IndexColumns(found[(int)Column.File], found[(int)Column.Start], found[(int)Column.End]);
                }
                return true;
            }

            private static bool IsInteger(string text) => int.TryParse(text.Trim(), out _);

            private static char DetectDelimiter(string line)
            {
                char[] candidates = [',', '\t', ';', '|'];
                char best = ',';
                int bestCount = 0;
                foreach (char c in candidates)
                {
                    int count = line.Count(ch => ch == c);
                    if (count > bestCount)
                    {
                        best = c;
                        bestCount = count;
                    }
                }
                return best;
            }

            /// <summary>แยก 1 บรรทัดแบบ CSV (รองรับ "..." และ "" ภายใน)</summary>
            private static List<string> ParseLine(string line, char delimiter)
            {
                var fields = new List<string>(4);
                var current = new StringBuilder();
                bool inQuotes = false;

                for (int i = 0; i < line.Length; i++)
                {
                    char c = line[i];
                    if (inQuotes)
                    {
                        inQuotes = AppendQuoted(line, ref i, current);
                    }
                    else if (c == '"' && IsBlank(current))
                    {
                        current.Clear();
                        inQuotes = true;
                    }
                    else if (c == delimiter)
                    {
                        fields.Add(current.ToString());
                        current.Clear();
                    }
                    else
                    {
                        current.Append(c);
                    }
                }

                fields.Add(current.ToString());
                return fields;
            }

            /// <summary>ตัวอักษรภายใน "..." — "" = เครื่องหมายคำพูด 1 ตัว, " เดี่ยว = จบช่อง</summary>
            /// <returns><c>true</c> ถ้ายังอยู่ใน "..."</returns>
            private static bool AppendQuoted(string line, ref int i, StringBuilder current)
            {
                char c = line[i];
                if (c != '"')
                {
                    current.Append(c);
                    return true;
                }
                if (i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                    return true;
                }
                return false;
            }

            private static bool IsBlank(StringBuilder text)
            {
                for (int i = 0; i < text.Length; i++)
                {
                    if (!char.IsWhiteSpace(text[i])) return false;
                }
                return true;
            }
        }

        /// <summary>เขียน index จากแผน (ใช้ตรวจสอบก่อนแยกจริง หรือเก็บไว้รันซ้ำโดยไม่ต้องอ่าน bookmark)</summary>
        public static void Write(string indexFile, IEnumerable<SplitJob> jobs)
        {
            FileUtil.EnsureParentFolder(indexFile);

            using var writer = new StreamWriter(indexFile, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), bufferSize: 1 << 16);
            writer.WriteLine("FileName,StartPage,EndPage,Title");
            foreach (var j in jobs.OrderBy(j => j.Index))
            {
                writer.Write(Quote(j.FileName));
                writer.Write(',');
                writer.Write(j.StartPage.ToString(CultureInfo.InvariantCulture));
                writer.Write(',');
                writer.Write(j.EndPage.ToString(CultureInfo.InvariantCulture));
                writer.Write(',');
                writer.WriteLine(Quote(j.Title));
            }
        }

        /// <summary>ใส่ "..." ให้ค่าใน CSV (escape " เป็น "" และแทนขึ้นบรรทัดใหม่ด้วยช่องว่าง)</summary>
        /// <param name="value">ค่าที่จะเขียน</param>
        public static string Quote(string value) =>
            "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal)
                        .Replace("\r", " ", StringComparison.Ordinal)
                        .Replace("\n", " ", StringComparison.Ordinal) + "\"";
    }
}
