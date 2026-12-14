using System.Globalization;

namespace itext.pdfbookmark.filesplit.Localization
{
    /// <summary>
    /// ภาษาของข้อความบนหน้าจอและ log — ค่าเริ่มต้นอังกฤษ (ไม่ขึ้นกับภาษาของ Windows)
    /// เลือกด้วย --lang en|th ซึ่งใช้ได้กับทุกคำสั่ง (และกับเมนู: itext-utils --lang th)
    /// </summary>
    public static class Lang
    {
        public const string OptionName = "lang";
        public const string English = "en";
        public const string Thai = "th";

        private const string OptionToken = "--" + OptionName;

        /// <summary>ภาษาที่รองรับ เช่น "en, th"</summary>
        public static string SupportedList { get; } = string.Join(", ", English, Thai);

        /// <summary>culture ที่ใช้ค้นข้อความใน Messages.resx (ไม่ใช้จัดรูปแบบตัวเลข/วันที่)</summary>
        public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo(English);

        /// <summary>เปลี่ยนภาษา</summary>
        /// <param name="code">en หรือ th (ไม่สนตัวพิมพ์)</param>
        /// <exception cref="ArgumentException">ภาษาที่ไม่รองรับ</exception>
        public static void Set(string code)
        {
            string normalized = code.Trim().ToLowerInvariant();
            if (normalized is not (English or Thai))
            {
                throw new ArgumentException(Msg.F("Lang_Unsupported", code, SupportedList));
            }
            Culture = CultureInfo.GetCultureInfo(normalized);
        }

        /// <summary>
        /// อ่าน --lang &lt;code&gt; หรือ --lang=&lt;code&gt; จาก argument ทั้งหมด ตั้งภาษา แล้วคืน argument ที่เหลือ
        /// (ตัดออกก่อนส่งให้คำสั่ง เพื่อให้ทุกคำสั่งใช้ได้โดยไม่ต้องประกาศ option เอง)
        /// </summary>
        /// <param name="args">argument จาก command line</param>
        /// <exception cref="ArgumentException">--lang ไม่มีค่า หรือภาษาที่ไม่รองรับ</exception>
        public static string[] Apply(string[] args)
        {
            var rest = new List<string>(args.Length);
            bool expectValue = false;
            foreach (string token in args)
            {
                if (expectValue)
                {
                    Set(token);
                    expectValue = false;
                }
                else if (string.Equals(token, OptionToken, StringComparison.OrdinalIgnoreCase))
                {
                    expectValue = true;   // ค่าอยู่ใน token ถัดไป
                }
                else if (token.StartsWith(OptionToken + "=", StringComparison.OrdinalIgnoreCase))
                {
                    Set(token[(OptionToken.Length + 1)..]);
                }
                else
                {
                    rest.Add(token);
                }
            }

            if (expectValue) throw new ArgumentException(Msg.F("Lang_MissingValue", OptionName, SupportedList));
            return rest.ToArray();
        }
    }
}
