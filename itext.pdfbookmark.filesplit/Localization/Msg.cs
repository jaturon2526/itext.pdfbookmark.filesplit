using System.Globalization;
using System.Resources;

namespace itext.pdfbookmark.filesplit.Localization
{
    /// <summary>
    /// ข้อความบนหน้าจอ/log จาก Messages.resx (อังกฤษ) และ Messages.th.resx (ไทย) ตามภาษาที่เลือกใน <see cref="Lang"/>
    /// ตัวเลข/วันที่ในข้อความจัดรูปแบบด้วย InvariantCulture เสมอ (กันปีพุทธศักราชจาก th-TH)
    /// </summary>
    public static class Msg
    {
        /// <summary>ResourceManager ของข้อความ (เทสต์ใช้ตรวจว่า key ครบทั้งสองภาษา)</summary>
        public static ResourceManager Resources { get; } =
            new("itext.pdfbookmark.filesplit.Localization.Messages", typeof(Msg).Assembly);

        /// <summary>ข้อความตาม key (ไม่พบ = คืน key เพื่อให้เห็นชัดว่าขาด)</summary>
        /// <param name="key">ชื่อข้อความใน Messages.resx</param>
        public static string Get(string key) => Resources.GetString(key, Lang.Culture) ?? key;

        /// <summary>ข้อความตาม key แทนค่า {0} {1} ...</summary>
        /// <param name="key">ชื่อข้อความใน Messages.resx</param>
        /// <param name="args">ค่าที่แทนใน placeholder</param>
        public static string F(string key, params object?[] args) =>
            string.Format(CultureInfo.InvariantCulture, Get(key), args);
    }
}
