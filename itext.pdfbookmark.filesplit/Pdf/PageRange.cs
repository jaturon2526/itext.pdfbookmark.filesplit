using System.Globalization;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf
{
    public static class PageRange
    {
        /// <summary>
        /// จำนวนหน้าสูงสุดในช่วงแบบระบุปลาย (เช่น 1-500000) — กันการพิมพ์ผิดอย่าง 1-999999999
        /// ที่ทำให้ต้องสร้างชุดเลขหน้าหลายร้อยล้านตัวจนหน่วยความจำหมด (ใช้ "8-" สำหรับ "ถึงหน้าสุดท้าย")
        /// </summary>
        public const int MaxExplicitRange = 1_000_000;

        /// <summary>แปลง "1-3,5,8-" เป็นชุดเลขหน้า; null/ว่าง = ทุกหน้า (คืน null)</summary>
        /// <param name="text">ช่วงหน้าที่ผู้ใช้ระบุ</param>
        /// <param name="maxPage">หน้าสุดท้ายของเอกสาร (ถ้ารู้) — ช่วงที่เกินจะถูกตัดที่ค่านี้</param>
        /// <returns>ชุดเลขหน้า (ค่าลบ = ตั้งแต่หน้านั้นถึงหน้าสุดท้าย) หรือ null = ทุกหน้า</returns>
        /// <exception cref="ArgumentException">เมื่อรูปแบบไม่ถูกต้อง</exception>
        public static ISet<int>? Parse(string? text, int maxPage = int.MaxValue)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;

            var pages = new SortedSet<int>();
            foreach (string raw in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                AddPart(pages, raw, maxPage);
            }
            return pages;
        }

        /// <summary>เหมือน <see cref="Parse"/> แต่ "", "*" และ "all" = ทุกหน้า (คืน null)</summary>
        /// <param name="text">ช่วงหน้าที่ผู้ใช้ระบุ</param>
        /// <returns>ชุดเลขหน้า หรือ null = ทุกหน้า</returns>
        public static ISet<int>? ParseOrAll(string? text)
        {
            string t = (text ?? "").Trim();
            return t is "" or "*" || t.Equals("all", StringComparison.OrdinalIgnoreCase) ? null : Parse(t);
        }

        /// <summary>ตรวจว่าหน้านี้อยู่ในช่วงที่เลือกหรือไม่ (รองรับรูปแบบ "8-")</summary>
        /// <param name="pages">ผลจาก <see cref="Parse"/> (null = ทุกหน้า)</param>
        /// <param name="page">เลขหน้า (เริ่มที่ 1)</param>
        public static bool Contains(ISet<int>? pages, int page) =>
            pages == null || pages.Contains(page) || pages.Any(p => p < 0 && page >= -p);

        private static void AddPart(SortedSet<int> pages, string raw, int maxPage)
        {
            string[] parts = raw.Split('-', 2, StringSplitOptions.TrimEntries);
            int from = ParsePage(parts[0], raw);
            int to = from;
            if (parts.Length == 2)
            {
                to = parts[1].Length == 0 ? maxPage : ParsePage(parts[1], raw);   // "8-" = ถึงหน้าสุดท้าย
            }

            if (to < from) throw new ArgumentException(Msg.F("Range_Invalid", raw));
            if (to == int.MaxValue)
            {
                pages.Add(-from);   // เก็บเป็นค่าลบ = "ตั้งแต่หน้า from ถึงหน้าสุดท้าย"
                return;
            }

            to = Math.Min(to, maxPage);
            if ((long)to - from >= MaxExplicitRange)
            {
                throw new ArgumentException(Msg.F("Range_TooWide", raw, MaxExplicitRange, from));
            }
            for (int p = from; p <= to; p++) pages.Add(p);
        }

        private static int ParsePage(string s, string raw) =>
            int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v > 0
                ? v
                : throw new ArgumentException(Msg.F("Range_Invalid", raw));
    }
}
