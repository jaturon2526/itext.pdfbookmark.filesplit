using System.Globalization;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Cli
{
    /// <summary>อ่านค่า option ที่ใช้ซ้ำในหลายคำสั่ง (แทน ParseInt / ParseThreads ที่เคยเขียนซ้ำในแต่ละคำสั่ง)</summary>
    public static class ArgReader
    {
        public const int MaxThreads = 256;

        /// <summary>ค่า option ที่ไม่ว่าง หรือ null</summary>
        /// <param name="args">argument ที่ parse แล้ว</param>
        /// <param name="name">ชื่อ option (ไม่มี --)</param>
        public static string? GetNonEmpty(this ParsedArgs args, string name) =>
            args.Get(name) is { Length: > 0 } value ? value : null;

        /// <summary>path เต็มของ option หรือ null ถ้าไม่ระบุ</summary>
        /// <param name="args">argument ที่ parse แล้ว</param>
        /// <param name="name">ชื่อ option (ไม่มี --)</param>
        public static string? GetFullPathOrNull(this ParsedArgs args, string name) =>
            args.GetNonEmpty(name) is { } value ? ToFullPath(name, value) : null;

        /// <summary>path เต็มของ option ที่จำเป็น</summary>
        /// <param name="args">argument ที่ parse แล้ว</param>
        /// <param name="name">ชื่อ option (ไม่มี --)</param>
        /// <exception cref="ArgumentException">เมื่อไม่ได้ระบุ</exception>
        public static string GetRequiredFullPath(this ParsedArgs args, string name) =>
            ToFullPath(name, args.GetRequired(name));

        /// <summary>
        /// path เต็ม — ปฏิเสธค่าที่มี " (ชื่อไฟล์บน Windows มี " ไม่ได้)
        /// มักเกิดจาก \ ท้าย path ก่อนเครื่องหมายคำพูด เช่น "D:\out\" ที่ Windows อ่าน \" เป็นตัวอักษร
        /// ทำให้ option ที่ตามมาทั้งหมดถูกรวมเป็นค่าของ path นี้
        /// </summary>
        /// <param name="name">ชื่อ option (ไม่มี --)</param>
        /// <param name="value">ค่าที่ผู้ใช้ใส่</param>
        /// <exception cref="ArgumentException">เมื่อมีเครื่องหมาย "</exception>
        internal static string ToFullPath(string name, string value) =>
            value.Contains('"', StringComparison.Ordinal)
                ? throw new ArgumentException(Msg.F("Arg_PathHasQuote", name, value))
                : Path.GetFullPath(value);

        /// <summary>ตัวเลขจำนวนเต็มในช่วงที่กำหนด (ไม่ระบุ = ค่าเริ่มต้น)</summary>
        /// <param name="args">argument ที่ parse แล้ว</param>
        /// <param name="name">ชื่อ option (ไม่มี --)</param>
        /// <param name="defaultValue">ค่าเมื่อไม่ระบุ</param>
        /// <param name="min">ค่าต่ำสุดที่ยอมรับ</param>
        /// <param name="max">ค่าสูงสุดที่ยอมรับ</param>
        /// <exception cref="ArgumentException">เมื่อไม่ใช่ตัวเลขหรืออยู่นอกช่วง</exception>
        public static int GetInt(this ParsedArgs args, string name, int defaultValue, int min, int max)
        {
            string? text = args.Get(name);
            if (string.IsNullOrWhiteSpace(text)) return defaultValue;
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value >= min && value <= max
                ? value
                : throw new ArgumentException(Msg.F("Arg_NumberRange", name, min, max));
        }

        /// <summary>ตัวเลขทศนิยมในช่วงที่กำหนด (ไม่ระบุ = ค่าเริ่มต้น)</summary>
        /// <param name="args">argument ที่ parse แล้ว</param>
        /// <param name="name">ชื่อ option (ไม่มี --)</param>
        /// <param name="defaultValue">ค่าเมื่อไม่ระบุ</param>
        /// <param name="min">ค่าต่ำสุดที่ยอมรับ</param>
        /// <param name="max">ค่าสูงสุดที่ยอมรับ</param>
        /// <exception cref="ArgumentException">เมื่อไม่ใช่ตัวเลขหรืออยู่นอกช่วง</exception>
        public static float GetFloat(this ParsedArgs args, string name, float defaultValue, float min, float max)
        {
            string? text = args.Get(name);
            if (string.IsNullOrWhiteSpace(text)) return defaultValue;
            return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) && value >= min && value <= max
                ? value
                : throw new ArgumentException(Msg.F("Arg_NumberRange", name, min, max));
        }

        /// <summary>--threads (ค่าเริ่มต้น = จำนวน CPU)</summary>
        /// <param name="args">argument ที่ parse แล้ว</param>
        public static int GetThreads(this ParsedArgs args) =>
            args.GetThreads(Environment.ProcessorCount);

        /// <summary>--threads พร้อมค่าเริ่มต้นเฉพาะคำสั่ง</summary>
        /// <param name="args">argument ที่ parse แล้ว</param>
        /// <param name="defaultValue">ค่าเมื่อไม่ระบุ</param>
        public static int GetThreads(this ParsedArgs args, int defaultValue) =>
            args.GetInt(OptionNames.Threads, defaultValue, 1, MaxThreads);
    }
}
