using System.Text;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Cli
{
    /// <summary>
    /// อ่านรหัสผ่านจาก argument โดยไม่ต้องพิมพ์รหัสลงในคำสั่ง (กันรหัสค้างใน command history / script):
    ///   "-"          → ถามบนหน้าจอแบบซ่อนตัวอักษร
    ///   "env:NAME"   → อ่านจาก environment variable NAME
    ///   "file:PATH"  → อ่านบรรทัดแรกของไฟล์
    ///   อื่นๆ        → ใช้ค่านั้นตรงๆ
    /// </summary>
    public static class PasswordInput
    {
        public static string? Resolve(string? value, string label, bool confirm = false)
        {
            if (string.IsNullOrEmpty(value)) return null;

            if (value == "-")
            {
                string first = Prompt($"{label}: ");
                if (confirm)
                {
                    string second = Prompt(Msg.F("Pwd_Confirm", label));
                    if (first != second) throw new ArgumentException(Msg.F("Pwd_Mismatch", label));
                }
                return first.Length == 0 ? null : first;
            }

            if (value.StartsWith("env:", StringComparison.OrdinalIgnoreCase))
            {
                string name = value[4..];
                return Environment.GetEnvironmentVariable(name)
                       ?? throw new ArgumentException(Msg.F("Pwd_EnvMissing", name, label));
            }

            if (value.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                string path = value[5..].Trim('"');
                if (!File.Exists(path)) throw new ArgumentException(Msg.F("Pwd_FileMissing", path, label));
                return File.ReadLines(path, Encoding.UTF8).FirstOrDefault()?.TrimEnd('\r', '\n');
            }

            return value;
        }

        private static string Prompt(string text)
        {
            Console.Write(text);
            if (Console.IsInputRedirected)
            {
                return Console.ReadLine() ?? "";
            }

            var sb = new StringBuilder();
            while (true)
            {
                var key = Console.ReadKey(intercept: true);
                if (key.Key == ConsoleKey.Enter)
                {
                    Console.WriteLine();
                    return sb.ToString();
                }
                if (key.Key == ConsoleKey.Backspace)
                {
                    if (sb.Length > 0)
                    {
                        sb.Length--;
                        Console.Write("\b \b");
                    }
                    continue;
                }
                if (!char.IsControl(key.KeyChar))
                {
                    sb.Append(key.KeyChar);
                    Console.Write('*');
                }
            }
        }
    }
}
