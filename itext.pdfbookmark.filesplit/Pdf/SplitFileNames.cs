namespace itext.pdfbookmark.filesplit.Pdf
{
    /// <summary>สร้างชื่อไฟล์ที่ปลอดภัยบน Windows และไม่ซ้ำกัน (ทำครั้งเดียวตอนวางแผน ไม่ต้อง lock ตอน parallel)</summary>
    internal sealed class SplitFileNames
    {
        private const int MaxNameLength = 200;
        private static readonly HashSet<char> InvalidChars = [.. Path.GetInvalidFileNameChars()];
        private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        };

        private readonly HashSet<string> _used;

        public SplitFileNames(int capacity)
        {
            _used = new HashSet<string>(capacity, StringComparer.OrdinalIgnoreCase);   // NTFS ไม่แยกตัวพิมพ์
        }

        public int RenamedCount { get; private set; }

        public string Next(string title, int index)
        {
            string name = Sanitize(title);
            if (name.Length == 0)
            {
                name = $"bookmark_{index:D7}";
            }

            string candidate = name + ".pdf";
            if (_used.Add(candidate))
            {
                return candidate;
            }

            // ชื่อซ้ำ → เติม _2, _3 ... จนได้ชื่อที่ยังไม่ถูกใช้ (จบแน่นอน: ชื่อที่ใช้แล้วมีจำนวนจำกัด)
            int n = 2;
            candidate = $"{name}_{n}.pdf";
            while (!_used.Add(candidate))
            {
                n++;
                candidate = $"{name}_{n}.pdf";
            }
            RenamedCount++;
            return candidate;
        }

        private static string Sanitize(string title)
        {
            // title อาจมี path ติดมา เช่น D:\archive\A001 → ใช้เฉพาะส่วนสุดท้าย
            ReadOnlySpan<char> span = title.AsSpan().Trim();
            int slash = span.LastIndexOfAny('\\', '/');
            if (slash >= 0) span = span[(slash + 1)..];

            if (span.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                span = span[..^4];
            }

            var chars = new char[span.Length];
            for (int i = 0; i < span.Length; i++)
            {
                char c = span[i];
                chars[i] = InvalidChars.Contains(c) ? '_' : c;
            }

            string name = new string(chars).Trim().TrimEnd('.', ' ');
            if (name.Length > MaxNameLength) name = name[..MaxNameLength].TrimEnd('.', ' ');
            if (ReservedNames.Contains(name)) name = "_" + name;
            return name;
        }
    }
}
