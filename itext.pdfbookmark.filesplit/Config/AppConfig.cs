using System.Text.Json;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Config
{
    public sealed class AppConfig
    {
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        /// <summary>โฟลเดอร์ log (null = ใช้ค่าเริ่มต้น)</summary>
        public string? LogPath { get; set; }

        /// <summary>โฟลเดอร์ usage report ของ iText licensing (null = ใช้ค่าเริ่มต้น)</summary>
        public string? LicenseReportPath { get; set; }

        public static AppConfig Load()
        {
            try
            {
                if (File.Exists(AppPaths.ConfigFile))
                {
                    return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(AppPaths.ConfigFile), JsonOptions) ?? new AppConfig();
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                Console.Error.WriteLine(Msg.F("Config_ReadFailed", AppPaths.ConfigFile, ex.Message));
            }
            return new AppConfig();
        }

        public void Save()
        {
            Directory.CreateDirectory(AppPaths.DataDirectory);
            IO.FileUtil.WriteAllTextAtomic(AppPaths.ConfigFile, JsonSerializer.Serialize(this, JsonOptions));
        }

        public string ResolveLogDirectory() =>
            string.IsNullOrWhiteSpace(LogPath) ? AppPaths.DefaultLogDirectory : LogPath;

        public string ResolveLicenseReportDirectory() =>
            string.IsNullOrWhiteSpace(LicenseReportPath) ? AppPaths.DefaultLicenseReportDirectory : LicenseReportPath;
    }
}
