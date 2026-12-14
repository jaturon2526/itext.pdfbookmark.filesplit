using System.Text;
using iText.Kernel.Pdf;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf
{
    /// <summary>
    /// เวอร์ชัน PDF ของไฟล์ที่แยกออกมา (--pdf-version) — กำหนด header และชุดฟีเจอร์ที่ iText เขียน
    /// ไม่ใช่การแปลงเป็น PDF/A และไม่ลดฟีเจอร์ของต้นฉบับให้เอง
    /// </summary>
    public static class SplitPdfVersions
    {
        public const string Default = "1.7";

        private const int HeaderScanBytes = 1024;
        private const string HeaderMarker = "%PDF-";

        private static readonly Dictionary<string, PdfVersion> Supported = new(StringComparer.Ordinal)
        {
            ["1.4"] = PdfVersion.PDF_1_4,
            ["1.5"] = PdfVersion.PDF_1_5,
            ["1.6"] = PdfVersion.PDF_1_6,
            ["1.7"] = PdfVersion.PDF_1_7,
            ["2.0"] = PdfVersion.PDF_2_0,
        };

        /// <summary>รายการที่รองรับ สำหรับข้อความ help/error เช่น "1.4, 1.5, 1.6, 1.7, 2.0"</summary>
        public static string SupportedList { get; } = string.Join(", ", Supported.Keys);

        /// <summary>แปลงข้อความเป็นเวอร์ชันที่รองรับ (ว่าง = 1.7)</summary>
        /// <param name="text">เช่น "1.5" (ยอมรับ "2" เป็น 2.0)</param>
        /// <exception cref="ArgumentException">ไม่อยู่ในรายการที่รองรับ</exception>
        public static PdfVersion Parse(string? text)
        {
            string key = string.IsNullOrWhiteSpace(text) ? Default : text.Trim();
            if (key == "2") key = "2.0";

            return Supported.TryGetValue(key, out var version)
                ? version
                : throw new ArgumentException(Msg.F("Version_Unsupported", text, SupportedList));
        }

        /// <summary>อ่านเวอร์ชันจาก header ของไฟล์ (%PDF-x.y) โดยไม่เปิดด้วย iText — null ถ้าอ่านไม่ได้</summary>
        /// <param name="file">ไฟล์ PDF</param>
        public static Version? ReadHeaderVersion(string file)
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var buffer = new byte[HeaderScanBytes];
                int read = stream.Read(buffer, 0, buffer.Length);
                return ParseHeader(Encoding.Latin1.GetString(buffer, 0, read));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>true เมื่อต้นฉบับมีเวอร์ชันสูงกว่าที่เลือกเขียน</summary>
        /// <param name="source">เวอร์ชันของต้นฉบับ (null = ไม่ทราบ → false)</param>
        /// <param name="target">เวอร์ชันที่เลือก</param>
        public static bool IsSourceNewer(Version? source, PdfVersion target) =>
            source is not null && source > ToVersion(target);

        /// <summary>ชื่อสำหรับแสดงผล เช่น "1.7"</summary>
        /// <param name="version">เวอร์ชัน PDF</param>
        public static string Label(PdfVersion version) => ToVersion(version).ToString(2);

        internal static Version? ParseHeader(string head)
        {
            int at = head.IndexOf(HeaderMarker, StringComparison.Ordinal);
            if (at < 0) return null;

            int start = at + HeaderMarker.Length;
            int end = start;
            while (end < head.Length && end - start < 5 && (char.IsAsciiDigit(head[end]) || head[end] == '.')) end++;

            return Version.TryParse(head.AsSpan(start, end - start), out var version) ? version : null;
        }

        private static Version ToVersion(PdfVersion version)
        {
            string key = Supported.FirstOrDefault(kv => ReferenceEquals(kv.Value, version)).Key ?? Default;
            return Version.Parse(key);
        }
    }
}
