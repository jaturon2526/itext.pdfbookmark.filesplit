using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;
using iText.Licensing.Base;
using iText.Licensing.Base.Reporting;
using itext.pdfbookmark.filesplit.Config;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Security
{
    /// <summary>ติดตั้ง / โหลด / ตรวจสถานะ license ของ iText</summary>
    [SupportedOSPlatform("windows")]
    public static class LicenseService
    {
        private static bool _loaded;
        private static string? _reportingDirectory;

        public static void Install(string licenseJsonPath, bool verify)
        {
            EnsureWindows();

            if (!File.Exists(licenseJsonPath))
            {
                throw new FileNotFoundException(Msg.F("License_FileMissing", licenseJsonPath), licenseJsonPath);
            }

            byte[] plain = File.ReadAllBytes(licenseJsonPath);
            try
            {
                try
                {
                    using var json = JsonDocument.Parse(new MemoryStream(plain, writable: false));  // Stream รองรับไฟล์ที่มี BOM
                }
                catch (JsonException ex)
                {
                    throw new LicenseException(Msg.F("License_NotJson", ex.Message), ex);
                }

                if (verify)
                {
                    AppLog.Info(Msg.Get("License_Testing"));
                    LoadIntoIText(plain);
                    AppLog.Info(Msg.Get("License_Valid"));
                }

                LicenseVault.Save(plain);
                AppLog.Info(Msg.F("License_Installed", AppPaths.LicenseFile));
                AppLog.Warn(Msg.F("License_SourceStillThere", licenseJsonPath));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }

        /// <summary>
        /// โหลด license ที่ติดตั้งไว้เข้า iText (ถอดรหัสในหน่วยความจำ ไม่เขียนไฟล์ชั่วคราว)
        /// คืนค่า false ถ้ายังไม่ได้ติดตั้ง license
        /// </summary>
        public static bool LoadInstalledLicense()
        {
            if (_loaded) return true;
            EnsureWindows();

            if (!LicenseVault.IsInstalled)
            {
                return false;
            }

            byte[] plain = LicenseVault.Load();
            try
            {
                LoadIntoIText(plain);
                _loaded = true;
                AppLog.Debug(Msg.Get("License_Loaded"));
                return true;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }

        public static void PrintStatus()
        {
            EnsureWindows();

            Console.WriteLine($"Data folder : {AppPaths.DataDirectory}");
            Console.WriteLine(Msg.Get("License_StatusProtection"));
            if (LicenseVault.HasLegacyKey) Console.WriteLine(Msg.Get("License_StatusLegacyKey"));
            if (!LicenseVault.IsInstalled)
            {
                Console.WriteLine(Msg.Get("License_StatusNone"));
                return;
            }

            Console.WriteLine(Msg.F("License_StatusInstalled", File.GetLastWriteTime(AppPaths.LicenseFile)));
            byte[] plain = LicenseVault.Load();   // throw ถ้าถอดรหัสไม่ได้
            CryptographicOperations.ZeroMemory(plain);
            Console.WriteLine(Msg.Get("License_StatusDecrypt"));
        }

        public static void Remove()
        {
            EnsureWindows();
            LicenseVault.Remove();
            AppLog.Info(Msg.Get("License_Removed"));
        }

        private static void LoadIntoIText(byte[] plain)
        {
            // ต้องเรียกก่อน LoadLicenseFile ไม่เช่นนั้น iText จะส่ง usage report ออก internet ทุกครั้ง
            ConfigureLocalReporting();

            try
            {
                using var stream = new MemoryStream(plain, writable: false);
                LicenseKey.LoadLicenseFile(stream);
            }
            catch (Exception ex) when (ex is not LicenseException)
            {
                throw new LicenseException(Msg.F("License_LoadFailed", ex.Message), ex);
            }
        }

        /// <summary>
        /// เก็บ usage report ของ iText licensing ไว้ในเครื่อง (แยกจาก log, ตั้งด้วย set-log-path --report-path)
        /// แทนการส่งไป server ของ iText จึงไม่ต้องต่อเน็ตทุกครั้งที่รัน
        /// </summary>
        public static void ConfigureLocalReporting()
        {
            string directory = AppConfig.Load().ResolveLicenseReportDirectory();
            if (string.Equals(_reportingDirectory, directory, StringComparison.OrdinalIgnoreCase)) return;

            try
            {
                Directory.CreateDirectory(directory);
                LicenseKeyReportingConfigurer.UseLocalReporting(directory);
                _reportingDirectory = directory;
                AppLog.Debug($"iText license local reporting: {directory}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or iText.Commons.Exceptions.ITextException)
            {
                throw new LicenseException(Msg.F("License_ReportingFailed", directory, ex.Message), ex);
            }
        }

        private static void EnsureWindows()
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException(Msg.Get("License_DpapiWindowsOnly"));
            }
        }
    }
}
