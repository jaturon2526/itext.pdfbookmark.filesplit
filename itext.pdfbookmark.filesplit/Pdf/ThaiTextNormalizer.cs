using System.Text;

namespace itext.pdfbookmark.filesplit.Pdf
{
    /// <summary>
    /// แก้ข้อความไทยที่ดึงจาก PDF แล้วเพี้ยนเพราะ ToUnicode ของฟอนต์ (ไม่ใช่ปัญหาของ iText):
    /// สระอำที่ตามด้วย "า" ซ้ำ, นิคหิต + า, วรรณยุกต์รหัส PUA ของฟอนต์ไทยรุ่นเก่า (U+F700–U+F71A),
    /// U+0E00 ที่ฟอนต์ใช้แทนช่องว่าง, อักขระควบคุมจากฟอนต์บาร์โค้ด และช่องว่างที่คั่นระหว่างพยัญชนะกับสระ/วรรณยุกต์
    /// ข้อความที่ไม่มีจุดต้องแก้จะคืน instance เดิม (ไม่จอง memory) เพราะถูกเรียกทุกหน้าตอน split
    /// </summary>
    internal static class ThaiTextNormalizer
    {
        private const char SaraAa = 'า';
        private const char SaraAm = 'ำ';
        private const char Nikhahit = 'ํ';
        private const char UnassignedSpace = '฀';
        private const char PuaFirst = '';

        /// <summary>U+F700–U+F71A (ตำแหน่งเยื้องของสระ/วรรณยุกต์ในฟอนต์ไทยรุ่นเก่า) → อักษรไทยมาตรฐาน</summary>
        private static ReadOnlySpan<char> PuaMap =>
        [
            'ฐ', 'ิ', 'ี', 'ึ', 'ื', '่', '้', '๊', // F700–F707
            '๋', '์', '่', '้', '๊', '๋', '์', 'ญ', // F708–F70F
            'ั', 'ํ', '็', '่', '้', '๊', '๋', '์', // F710–F717
            'ุ', 'ู', 'ฺ',                                                   // F718–F71A
        ];

        public static string Normalize(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            return NeedsWork(text) ? NormalizeCore(text, null) : text;
        }

        /// <summary>
        /// Normalize and record, for each output char, the index of the source char it came from
        /// (used by redact to map regex matches on normalized text back to glyph boxes).
        /// A char merged from several source chars (e.g. "ํา" → "ำ") points at the last of them.
        /// </summary>
        public static string Normalize(string text, List<int> sourceIndex)
        {
            ArgumentNullException.ThrowIfNull(text);
            ArgumentNullException.ThrowIfNull(sourceIndex);
            sourceIndex.Clear();
            if (NeedsWork(text)) return NormalizeCore(text, sourceIndex);

            for (int i = 0; i < text.Length; i++) sourceIndex.Add(i);
            return text;
        }

        private static string NormalizeCore(string text, List<int>? map)
        {
            var sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = Map(text[i]);
                if (c == '\t' || c == UnassignedSpace)
                {
                    sb.Append(' ');
                    map?.Add(i);
                }
                else if (c < ' ' && c is not ('\r' or '\n'))
                {
                    // control character from barcode/symbol fonts: drop
                }
                else if (c == SaraAa && TryFixSaraAm(sb, map, i))
                {
                    // "ำา" → "ำ", "ํา" → "ำ", "ํ่า" / "ำ่า" → "่ำ"
                }
                else
                {
                    if (IsCombiningMark(c)) TrimSpacesAfterThai(sb, map);
                    sb.Append(c);
                    map?.Add(i);
                }
            }
            return sb.ToString();
        }

        /// <summary>ตรวจรอบเดียวว่ามีจุดที่ต้องแก้หรือไม่ (เงื่อนไขเดียวกับใน <see cref="Normalize"/>)</summary>
        private static bool NeedsWork(ReadOnlySpan<char> text)
        {
            char beforePrevious = '\0';
            char previous = '\0';
            foreach (char c in text)
            {
                if ((c < ' ' && c is not ('\r' or '\n'))
                    || c == UnassignedSpace
                    || IsPua(c)
                    || (c == SaraAa && (previous is SaraAm or Nikhahit || (IsTone(previous) && beforePrevious is Nikhahit or SaraAm)))
                    || (previous == ' ' && IsCombiningMark(c)))
                {
                    return true;
                }
                beforePrevious = previous;
                previous = c;
            }
            return false;
        }

        private static bool IsPua(char c) => c >= PuaFirst && c < PuaFirst + PuaMap.Length;

        private static char Map(char c) => IsPua(c) ? PuaMap[c - PuaFirst] : c;

        private static bool IsThai(char c) => c is >= 'ก' and <= '๛';

        private static bool IsTone(char c) => c is >= '่' and <= '๋';

        /// <summary>สระบน/ล่างและวรรณยุกต์ที่ต้องเกาะพยัญชนะ (ไม่มีทางอยู่หลังช่องว่าง)</summary>
        private static bool IsCombiningMark(char c) =>
            c is 'ั' or (>= 'ิ' and <= 'ฺ') or (>= '็' and <= '๎');

        private static bool TryFixSaraAm(StringBuilder sb, List<int>? map, int source)
        {
            int n = sb.Length;
            if (n >= 1 && sb[n - 1] == SaraAm)
            {
                if (map != null) map[n - 1] = source;
                return true;
            }
            if (n >= 1 && sb[n - 1] == Nikhahit)
            {
                sb[n - 1] = SaraAm;
                if (map != null) map[n - 1] = source;
                return true;
            }
            // "ํ่า" or "ำ่า" (sara am drawn before the tone, then "า") → "่ำ"
            if (n >= 2 && IsTone(sb[n - 1]) && sb[n - 2] is Nikhahit or SaraAm)
            {
                sb[n - 2] = sb[n - 1];
                sb[n - 1] = SaraAm;
                if (map != null)
                {
                    map[n - 2] = map[n - 1];
                    map[n - 1] = source;
                }
                return true;
            }
            return false;
        }

        /// <summary>ตัดช่องว่างท้ายข้อความ ถ้าก่อนช่องว่างเป็นอักษรไทย (ข้อความจัดชิดขอบที่ PDF ใส่ช่องว่างก่อนสระ)</summary>
        private static void TrimSpacesAfterThai(StringBuilder sb, List<int>? map)
        {
            int end = sb.Length;
            int start = end;
            while (start > 0 && sb[start - 1] == ' ') start--;
            if (start < end && start > 0 && IsThai(sb[start - 1]))
            {
                sb.Length = start;
                map?.RemoveRange(start, end - start);
            }
        }
    }
}
