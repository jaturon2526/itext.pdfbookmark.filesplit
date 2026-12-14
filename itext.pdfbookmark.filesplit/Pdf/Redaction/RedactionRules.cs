using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using iText.Kernel.Colors;
using itext.pdfbookmark.filesplit.Pdf.Templating;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf.Redaction
{
    /// <summary>
    /// พื้นที่ที่ต้องปิด 1 กล่อง — พิกัดวัดจาก "มุมบนซ้าย" ของหน้า (เหมือนเวลาวัดบนหน้าจอ/ไม้บรรทัด)
    /// โปรแกรมแปลงเป็นพิกัด PDF (มุมล่างซ้าย) ให้เอง
    /// </summary>
    public sealed record RedactArea(ISet<int>? Pages, float Left, float Top, float Width, float Height, Color? Color, string Source);

    public sealed class RedactionRules
    {
        /// <summary>
        /// เวลาสูงสุดที่ regex 1 ตัวใช้ค้นข้อความ 1 ครั้ง — กัน ReDoS (regex ที่ backtrack แบบ exponential
        /// จาก --regex / --regex-file ทำให้โปรแกรมค้างไม่จบ) เกินเวลาจะได้ RegexMatchTimeoutException
        /// </summary>
        public static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(2);

        public List<RedactArea> Areas { get; } = new();

        /// <summary>regex ที่ compile แล้ว (Regex เป็น thread-safe ใช้ร่วมกันทุก thread ได้)</summary>
        public List<(string Name, Regex Pattern)> Patterns { get; } = new();

        public bool IsEmpty => Areas.Count == 0 && Patterns.Count == 0;

        /// <summary>รูปแบบสำเร็จรูปที่ใช้บ่อย (--preset)</summary>
        public static readonly IReadOnlyDictionary<string, string> Presets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // เลขประจำตัวประชาชน 13 หลัก: 1234567890123 หรือ 1-2345-67890-12-3
            ["thai-id"] = @"(?<!\d)\d[- ]?\d{4}[- ]?\d{5}[- ]?\d{2}[- ]?\d(?!\d)",
            // เบอร์โทรไทย: 02-123-4567, 081-234-5678, 0812345678, +66 81 234 5678
            ["phone"] = @"(?<!\d)(?:\+66[- ]?|0)\d{1,2}[- ]?\d{3}[- ]?\d{3,4}(?!\d)",
            // domain แยกเป็นชุด label+จุด ไม่ให้ [.] ซ้อนกับ \. จนเกิด backtracking แบบ polynomial (Sonar S5852)
            ["email"] = @"[A-Za-z0-9._%+\-]+@(?:[A-Za-z0-9\-]+\.)+[A-Za-z]{2,}",
            // เลขบัญชีธนาคาร 10 หลัก: 123-4-56789-0 หรือ 1234567890
            ["bank-account"] = @"(?<!\d)\d{3}[- ]?\d[- ]?\d{5}[- ]?\d(?!\d)",
            // เลขบัตรเครดิต 16 หลัก (คั่นด้วยช่องว่าง/ขีดได้)
            ["credit-card"] = @"(?<!\d)(?:\d{4}[- ]?){3}\d{4}(?!\d)",
        };

        /// <summary>เพิ่ม regex (ตรวจรูปแบบและ compile ก่อนเริ่มงาน)</summary>
        /// <param name="name">ชื่อที่แสดงในรายงาน</param>
        /// <param name="pattern">regex แบบ .NET</param>
        /// <param name="ignoreCase">ไม่สนตัวพิมพ์เล็กใหญ่</param>
        /// <exception cref="ArgumentException">เมื่อ regex ไม่ถูกต้อง</exception>
        public void AddPattern(string name, string pattern, bool ignoreCase)
        {
            var options = RegexOptions.CultureInvariant | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None);
            try
            {
                Patterns.Add((name, new Regex(pattern, options, MatchTimeout)));
            }
            catch (ArgumentException ex)
            {
                throw new ArgumentException(Msg.F("Rules_BadRegex", pattern, ex.Message), ex);
            }
        }

        public void AddPresets(string presets, bool ignoreCase)
        {
            foreach (string name in presets.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!Presets.TryGetValue(name, out var pattern))
                {
                    throw new ArgumentException(Msg.F("Rules_UnknownPreset", name, string.Join(", ", Presets.Keys)));
                }
                AddPattern(name, pattern, ignoreCase);
            }
        }

        /// <summary>1 บรรทัด = 1 regex, บรรทัดว่าง / ขึ้นต้นด้วย # ถูกข้าม</summary>
        public void AddPatternFile(string path, bool ignoreCase)
        {
            if (!File.Exists(path)) throw new FileNotFoundException(Msg.F("Rules_RegexFileMissing", path), path);
            int lineNumber = 0;
            foreach (string line in File.ReadLines(path, Encoding.UTF8))
            {
                lineNumber++;
                if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#')) continue;
                AddPattern($"{Path.GetFileName(path)}:{lineNumber}", line.Trim(), ignoreCase);
            }
        }

        /// <summary>
        /// --area "1:50,100,200,20;2-3:50,100,200,20;all:0,0,100,40"
        /// รูปแบบแต่ละกล่อง  หน้า:ซ้าย,บน,กว้าง,สูง
        /// </summary>
        public void AddInlineAreas(string spec, float unitScale, Color? defaultColor)
        {
            foreach (string part in spec.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                int colon = part.IndexOf(':', StringComparison.Ordinal);
                if (colon <= 0) throw new ArgumentException(Msg.F("Rules_AreaFormat", part));

                var numbers = part[(colon + 1)..].Split(',', StringSplitOptions.TrimEntries);
                AddArea(part[..colon], numbers, unitScale, defaultColor, null, $"--area '{part}'");
            }
        }

        /// <summary>
        /// ไฟล์ CSV: pages,left,top,width,height[,color]  (มี header หรือไม่ก็ได้)
        /// </summary>
        public void AddAreaFile(string path, float unitScale, Color? defaultColor)
        {
            if (!File.Exists(path)) throw new FileNotFoundException(Msg.F("Rules_AreaFileMissing", path), path);

            using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            int row = 0;
            foreach (var fields in CsvParser.ReadRows(reader, ','))
            {
                row++;
                if (fields.Count == 0 || fields[0].TrimStart().StartsWith('#')) continue;
                if (row == 1 && !float.TryParse(fields.ElementAtOrDefault(1), NumberStyles.Float, CultureInfo.InvariantCulture, out _)) continue; // header

                if (fields.Count < 5) throw new ArgumentException(Msg.F("Rules_AreaRowFields", Path.GetFileName(path), row));
                AddArea(fields[0], fields.Skip(1).Take(4).ToArray(), unitScale, defaultColor,
                        fields.Count > 5 ? fields[5] : null, Msg.F("Rules_AreaRow", Path.GetFileName(path), row));
            }
        }

        private void AddArea(string pages, string[] numbers, float unitScale, Color? defaultColor, string? color, string source)
        {
            if (numbers.Length != 4) throw new ArgumentException(Msg.F("Rules_FourValues", source));

            var values = numbers.Select(n => float.TryParse(n.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float v)
                    ? v
                    : throw new ArgumentException(Msg.F("Rules_NotNumber", source, n)))
                .ToArray();
            if (values[2] <= 0 || values[3] <= 0) throw new ArgumentException(Msg.F("Rules_PositiveSize", source));

            Areas.Add(new RedactArea(PageRange.ParseOrAll(pages),
                values[0] * unitScale, values[1] * unitScale, values[2] * unitScale, values[3] * unitScale,
                string.IsNullOrWhiteSpace(color) ? defaultColor : ParseColor(color),
                source));
        }

        /// <summary>black | white | none | #RRGGBB</summary>
        public static Color? ParseColor(string text)
        {
            string c = text.Trim().ToLowerInvariant();
            switch (c)
            {
                case "black": return ColorConstants.BLACK;
                case "white": return ColorConstants.WHITE;
                case "none" or "transparent": return null;
            }

            if (c.StartsWith('#') && c.Length == 7
                && int.TryParse(c[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
            {
                return new DeviceRgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
            }
            throw new ArgumentException(Msg.F("Rules_BadColor", text));
        }

        public static float UnitScale(string? units) => (units ?? "pt").Trim().ToLowerInvariant() switch
        {
            "pt" or "point" or "points" => 1f,
            "mm" => 72f / 25.4f,
            "cm" => 72f / 2.54f,
            "in" or "inch" => 72f,
            var u => throw new ArgumentException(Msg.F("Rules_BadUnits", u)),
        };
    }
}
