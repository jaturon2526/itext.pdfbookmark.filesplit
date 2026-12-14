using itext.pdfbookmark.filesplit.Cli;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Pdf.Watermark;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Commands
{
    /// <summary>
    /// จัดการรายชื่อฟอนต์ในเครื่อง (ใช้กับ --font ของ watermark และคำสั่งอื่นในอนาคต)
    /// รายชื่อเก็บไว้ใน font-cache.json — ติดตั้งฟอนต์ใหม่แล้วให้รัน fonts --refresh
    /// </summary>
    public static class FontsCommand
    {
        public static int Run(ParsedArgs args)
        {
            if (args.GetFlag("refresh"))
            {
                var refreshed = SystemFonts.Refresh();
                AppLog.Info(Msg.F("Fonts_Refreshed", refreshed.Count));
            }

            string? filter = args.Get("filter");
            bool showPath = args.GetFlag("path");

            var fonts = SystemFonts.All
                .Where(f => string.IsNullOrWhiteSpace(filter)
                            || f.Family.Contains(filter, StringComparison.OrdinalIgnoreCase)
                            || f.FullName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                            || f.FontName.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .ToList();

            Console.WriteLine();
            Console.WriteLine($"{"Family",-32} {"Font name",-36} {(showPath ? "Path" : "File")}");
            Console.WriteLine(new string('-', 100));
            foreach (var f in fonts)
            {
                Console.WriteLine($"{f.Family,-32} {f.FontName,-36} {(showPath ? f.Path : Path.GetFileName(f.Path))}");
            }
            Console.WriteLine();
            Console.WriteLine(Msg.F("Fonts_Found", fonts.Count, string.IsNullOrWhiteSpace(filter) ? "" : Msg.F("Fonts_Matching", filter)));
            Console.WriteLine(Msg.F("Fonts_CacheTime", SystemFonts.CacheTime, SystemFonts.CacheFile));
            Console.WriteLine(Msg.F("Fonts_Folders", string.Join(", ", SystemFonts.Folders().Where(Directory.Exists))));
            Console.WriteLine(Msg.Get("Fonts_RefreshHint"));
            return ExitCodes.Success;
        }
    }
}
