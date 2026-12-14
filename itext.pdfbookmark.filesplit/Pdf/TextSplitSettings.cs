using System.Globalization;
using System.Text.RegularExpressions;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf
{
    /// <summary>เมื่อไหร่จึงเริ่มไฟล์ใหม่ (split --split-by text)</summary>
    public enum TextGroupMode
    {
        /// <summary>เจอค่าที่ต่างจากกลุ่มปัจจุบัน (ใช้ได้ทั้งเลขอยู่เฉพาะหน้าแรก และเลขพิมพ์ซ้ำทุกหน้า) — ค่าเริ่มต้น</summary>
        Change,

        /// <summary>ทุกหน้าที่เจอค่า = หน้าแรกของไฟล์ใหม่ (แม้ค่าเท่ากับกลุ่มก่อนหน้า)</summary>
        Match,
    }

    /// <summary>
    /// กรอบที่ใช้อ่านข้อความ — วัดจาก "มุมบนซ้าย" ของ CropBox หน่วย point (เหมือน redact --area)
    /// </summary>
    public sealed record TextRegion(float Left, float Top, float Width, float Height)
    {
        /// <summary>"left,top,width,height" ในหน่วยที่เลือก (คูณ scale เป็น point)</summary>
        public static TextRegion Parse(string text, float unitScale)
        {
            var parts = text.Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length != 4) throw new ArgumentException(Msg.F("TextSplit_RegionFormat", text));

            var values = new float[4];
            for (int i = 0; i < 4; i++)
            {
                if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]) || !float.IsFinite(values[i]))
                {
                    throw new ArgumentException(Msg.F("TextSplit_RegionFormat", text));
                }
            }
            if (values[0] < 0 || values[1] < 0 || values[2] <= 0 || values[3] <= 0)
            {
                throw new ArgumentException(Msg.F("TextSplit_RegionFormat", text));
            }

            return new TextRegion(values[0] * unitScale, values[1] * unitScale, values[2] * unitScale, values[3] * unitScale);
        }
    }

    /// <summary>ค่าตั้งของการแยกตามข้อความในกรอบ</summary>
    public sealed record TextSplitSettings(TextRegion Region, Regex Pattern, string StripChars, TextGroupMode Mode)
    {
        /// <summary>ชื่อ group ใน regex ที่ใช้เป็นค่า (ถ้าไม่มี ใช้ข้อความที่ match ทั้งหมด)</summary>
        public const string ValueGroup = "value";

        /// <summary>เวลาสูงสุดของ regex ต่อหน้า — กัน ReDoS จาก --match</summary>
        public static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(2);

        public static Regex CompilePattern(string pattern)
        {
            try
            {
                return new Regex(pattern, RegexOptions.CultureInvariant, MatchTimeout);
            }
            catch (ArgumentException ex)
            {
                throw new ArgumentException(Msg.F("TextSplit_BadRegex", pattern, ex.Message), ex);
            }
        }

        public static TextGroupMode ParseMode(string? text) => (text ?? "change").Trim().ToLowerInvariant() switch
        {
            "change" => TextGroupMode.Change,
            "match" => TextGroupMode.Match,
            var other => throw new ArgumentException(Msg.F("TextSplit_BadGroupMode", other)),
        };

        /// <summary>
        /// ค่าจากข้อความในกรอบ: match แรกของ regex (group "value" ถ้ามี) แล้วลบตัวอักษรใน StripChars
        /// คืน null ถ้าไม่ match หรือเหลือค่าว่าง
        /// </summary>
        public string? ExtractValue(string? regionText)
        {
            if (string.IsNullOrEmpty(regionText)) return null;

            var match = Pattern.Match(regionText);
            if (!match.Success) return null;

            var group = match.Groups[ValueGroup];
            string value = group.Success ? group.Value : match.Value;
            if (StripChars.Length > 0)
            {
                value = string.Concat(value.Where(c => !StripChars.Contains(c)));
            }

            value = value.Trim();
            return value.Length == 0 ? null : value;
        }
    }

    /// <summary>กลุ่มหน้า 1 กลุ่ม = ไฟล์ผลลัพธ์ 1 ไฟล์</summary>
    public sealed record TextPageGroup(string Value, int StartPage, int EndPage);

    /// <summary>ผลการจัดกลุ่ม: กลุ่มหน้า, หน้าที่เจอค่า, หน้าก่อนเจอค่าแรก (ปก) ที่ถูกข้าม</summary>
    public sealed record TextGrouping(IReadOnlyList<TextPageGroup> Groups, int MatchedPages, int LeadingPagesSkipped);

    public static class TextPageGrouper
    {
        /// <summary>
        /// จัดกลุ่มหน้าจากค่าที่อ่านได้ของแต่ละหน้า (values[0] = หน้า 1, null = ไม่เจอค่า)
        /// - หน้าก่อนเจอค่าแรก: ข้าม
        /// - Change: เริ่มกลุ่มใหม่เมื่อค่าต่างจากกลุ่มปัจจุบัน; Match: เริ่มกลุ่มใหม่ทุกครั้งที่เจอค่า
        /// - หน้าที่ไม่เจอค่า (หรือค่าเดิมในโหมด Change) รวมเข้ากลุ่มปัจจุบัน
        /// </summary>
        public static TextGrouping Group(IReadOnlyList<string?> values, TextGroupMode mode)
        {
            var groups = new List<TextPageGroup>();
            int matched = 0;
            int leading = 0;
            string? current = null;
            int start = 0;

            for (int i = 0; i < values.Count; i++)
            {
                int page = i + 1;
                string? value = values[i];
                if (value != null) matched++;

                if (current == null)
                {
                    if (value == null)
                    {
                        leading++;
                        continue;
                    }
                    current = value;
                    start = page;
                    continue;
                }

                bool startsNew = value != null && (mode == TextGroupMode.Match || !string.Equals(value, current, StringComparison.Ordinal));
                if (startsNew)
                {
                    groups.Add(new TextPageGroup(current, start, page - 1));
                    current = value;
                    start = page;
                }
            }

            if (current != null) groups.Add(new TextPageGroup(current, start, values.Count));
            return new TextGrouping(groups, matched, leading);
        }
    }
}
