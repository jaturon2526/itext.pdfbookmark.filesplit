using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using itext.pdfbookmark.filesplit.Config;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Security
{
    /// <summary>
    /// เก็บ license แบบเข้ารหัสด้วย Windows DPAPI (LocalMachine + entropy เฉพาะแอป) โดยตรง — ไม่มีไฟล์ key แยก
    /// ทุก user / Task Scheduler บนเครื่องเดียวกันใช้ license เดียวกันได้ แต่คัดลอกไปเครื่องอื่นจะถอดไม่ได้
    /// รูปแบบ license.dat v2: "ITXL" | version(1) | DPAPI blob (DPAPI มี MAC ตรวจว่าไฟล์ถูกแก้ไขหรือไม่)
    /// v1 (เดิม): "ITXL" | 1 | nonce(12) | tag(16) | AES-256-GCM ciphertext โดย key อยู่ใน secret.key — ถูก migrate เป็น v2 อัตโนมัติ
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static class LicenseVault
    {
        private static readonly byte[] Magic = "ITXL"u8.ToArray();
        internal const byte FormatVersion = 2;
        private const byte LegacyFormatVersion = 1;
        private const int HeaderSize = 5;   // Magic + version

        // entropy เพิ่มเติม: โปรแกรมอื่นบนเครื่องเดียวกันเรียก DPAPI ตรงๆ จะถอดไม่ได้ถ้าไม่รู้ค่านี้
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("itext.pdfbookmark.filesplit|license.dat|v2");

        public static bool IsInstalled => File.Exists(AppPaths.LicenseFile);

        /// <summary>มี secret.key ของรูปแบบเดิมค้างอยู่ (ใช้แค่ตอน migrate license.dat v1)</summary>
        public static bool HasLegacyKey => File.Exists(AppPaths.LegacySecretKeyFile);

        public static void Save(byte[] plainLicense) => Save(plainLicense, AppPaths.LicenseFile);

        internal static void Save(byte[] plainLicense, string licenseFile)
        {
            byte[] blob = ProtectedData.Protect(plainLicense, Entropy, DataProtectionScope.LocalMachine);
            byte[] output = [.. Magic, FormatVersion, .. blob];

            string? directory = Path.GetDirectoryName(Path.GetFullPath(licenseFile));
            if (directory is not null) Directory.CreateDirectory(directory);
            IO.FileUtil.WriteAllBytesAtomic(licenseFile, output);
        }

        /// <summary>ถอดรหัส license (คืนค่าเป็น byte[] ในหน่วยความจำ ผู้เรียกควร ZeroMemory หลังใช้)</summary>
        public static byte[] Load()
        {
            if (!IsInstalled)
            {
                throw new LicenseException(Msg.Get("Vault_NotInstalled"));
            }

            byte[] data = File.ReadAllBytes(AppPaths.LicenseFile);
            if (ReadVersion(data) != LegacyFormatVersion)
            {
                return Unprotect(data);
            }

            byte[] plain = LegacyKeyStore.DecryptV1(data, AppPaths.LegacySecretKeyFile);
            MigrateFromLegacy(plain);
            return plain;
        }

        internal static byte[] Load(string licenseFile) => Unprotect(File.ReadAllBytes(licenseFile));

        public static void Remove()
        {
            if (IsInstalled) File.Delete(AppPaths.LicenseFile);
            if (HasLegacyKey) File.Delete(AppPaths.LegacySecretKeyFile);
        }

        private static byte[] Unprotect(byte[] data)
        {
            byte version = ReadVersion(data);
            if (version != FormatVersion)
            {
                throw new LicenseException(Msg.F("Vault_Version", version));
            }

            try
            {
                return ProtectedData.Unprotect(data.AsSpan(HeaderSize).ToArray(), Entropy, DataProtectionScope.LocalMachine);
            }
            catch (CryptographicException ex)
            {
                throw new LicenseException(Msg.Get("Vault_DecryptFailed"), ex);
            }
        }

        private static byte ReadVersion(byte[] data)
        {
            if (data.Length <= HeaderSize || !data.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            {
                throw new LicenseException(Msg.Get("Vault_Invalid"));
            }
            return data[Magic.Length];
        }

        /// <summary>
        /// เขียน license.dat ใหม่เป็น v2 (atomic) แล้วลบ secret.key ที่ไม่ใช้แล้ว
        /// ถ้าเขียนไม่ได้ (เช่น user ทั่วไปไม่มีสิทธิ์เขียน ProgramData) ยังใช้ license จาก v1 ต่อได้ และจะลองใหม่ครั้งหน้า
        /// </summary>
        private static void MigrateFromLegacy(byte[] plain)
        {
            try
            {
                Save(plain);
                byte[] check = Load(AppPaths.LicenseFile);   // ยืนยันว่า v2 ถอดได้จริงก่อนลบ key เดิม
                CryptographicOperations.ZeroMemory(check);
                File.Delete(AppPaths.LegacySecretKeyFile);
                AppLog.Info(Msg.Get("Vault_Migrated"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or LicenseException)
            {
                AppLog.Warn(Msg.F("Vault_MigrateFailed", ex.Message));
            }
        }
    }
}
