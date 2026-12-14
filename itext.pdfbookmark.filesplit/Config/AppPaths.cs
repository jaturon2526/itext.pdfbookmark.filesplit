namespace itext.pdfbookmark.filesplit.Config
{
    /// <summary>
    /// ตำแหน่งไฟล์ของโปรแกรม ค่าเริ่มต้นอยู่ที่ %ProgramData%\ITextUtils
    /// เปลี่ยนได้ด้วย environment variable ITEXT_UTILS_HOME
    /// </summary>
    public static class AppPaths
    {
        public const string HomeEnvironmentVariable = "ITEXT_UTILS_HOME";

        public static string DataDirectory { get; } = ResolveDataDirectory();

        public static string ConfigFile => Path.Combine(DataDirectory, "config.json");
        /// <summary>key ของ license.dat รูปแบบเดิม (v1) — อ่านเฉพาะตอน migrate แล้วลบทิ้ง</summary>
        public static string LegacySecretKeyFile => Path.Combine(DataDirectory, "secret.key");
        public static string LicenseFile => Path.Combine(DataDirectory, "license.dat");
        public static string DefaultLogDirectory => Path.Combine(DataDirectory, "logs");
        public static string DefaultLicenseReportDirectory => Path.Combine(DataDirectory, "license-report");

        private static string ResolveDataDirectory()
        {
            string? custom = Environment.GetEnvironmentVariable(HomeEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(custom))
            {
                return Path.GetFullPath(custom);
            }

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "ITextUtils");
        }
    }
}
