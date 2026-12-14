using itext.pdfbookmark.filesplit.Cli;
using itext.pdfbookmark.filesplit.Config;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Commands
{
    /// <summary>
    /// ตั้งค่า 2 โฟลเดอร์ที่ใช้คนละจุดประสงค์:
    ///   --path        log ของโปรแกรมและ iText (ใช้ตรวจสอบปัญหา)
    ///   --report-path usage report ของ iText licensing (UseLocalReporting — ไม่ต้องต่อเน็ตทุกครั้ง)
    /// </summary>
    public static class SetLogPathCommand
    {
        public static int Run(ParsedArgs args)
        {
            var config = AppConfig.Load();

            if (args.GetFlag("show"))
            {
                PrintCurrent(config);
                return ExitCodes.Success;
            }

            if (args.GetFlag("reset"))
            {
                config.LogPath = null;
                config.LicenseReportPath = null;
            }
            else
            {
                ApplyPaths(config, args.GetFullPathOrNull("path"), args.GetFullPathOrNull("report-path"));
            }

            config.Save();
            AppLog.Initialize(config.ResolveLogDirectory());
            AppLog.Info($"Log path            : {config.ResolveLogDirectory()}");
            AppLog.Info($"License report path : {config.ResolveLicenseReportDirectory()}");
            return ExitCodes.Success;
        }

        private static void ApplyPaths(AppConfig config, string? logPath, string? reportPath)
        {
            if (logPath == null && reportPath == null)
            {
                throw new ArgumentException(Msg.Get("LogPath_NeedPath"));
            }
            if (logPath != null && reportPath != null
                && string.Equals(logPath.TrimEnd('\\', '/'), reportPath.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(Msg.Get("LogPath_SameFolder"));
            }

            if (logPath != null)
            {
                EnsureWritable(logPath);
                config.LogPath = logPath;
            }
            if (reportPath != null)
            {
                EnsureWritable(reportPath);
                config.LicenseReportPath = reportPath;
            }
        }

        private static void PrintCurrent(AppConfig config)
        {
            static string Mark(string? v) => string.IsNullOrWhiteSpace(v) ? Msg.Get("LogPath_Default") : "";

            Console.WriteLine($"Log path            : {config.ResolveLogDirectory()}{Mark(config.LogPath)}");
            Console.WriteLine($"Log file            : {AppLog.CurrentLogFile ?? "-"}");
            Console.WriteLine($"License report path : {config.ResolveLicenseReportDirectory()}{Mark(config.LicenseReportPath)}");
        }

        private static void EnsureWritable(string folder)
        {
            try
            {
                Directory.CreateDirectory(folder);
                string probe = Path.Combine(folder, $".write-test-{Guid.NewGuid():N}");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new ArgumentException(Msg.F("LogPath_NotWritable", folder, ex.Message));
            }
        }
    }
}
