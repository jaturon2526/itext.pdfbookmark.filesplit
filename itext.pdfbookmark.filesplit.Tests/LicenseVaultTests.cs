using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using itext.pdfbookmark.filesplit.Config;
using itext.pdfbookmark.filesplit.Security;

namespace itext.pdfbookmark.filesplit.Tests
{
    /// <summary>license.dat ใช้ DPAPI (LocalMachine) โดยตรง และ migrate รูปแบบเดิม (v1 + secret.key) อัตโนมัติ</summary>
    [SupportedOSPlatform("windows")]
    public sealed class LicenseVaultTests : IDisposable
    {
        private static readonly byte[] License = Encoding.UTF8.GetBytes("{\"licenseKey\":\"test\"}");

        public LicenseVaultTests() => Cleanup();

        public void Dispose() => Cleanup();

        [Fact]
        public void Save_ThenLoad_ReturnsSameBytesWithoutSecretKey()
        {
            LicenseVault.Save(License);

            Assert.Equal(License, LicenseVault.Load());
            Assert.False(File.Exists(AppPaths.LegacySecretKeyFile));
            byte[] data = File.ReadAllBytes(AppPaths.LicenseFile);
            Assert.Equal("ITXL"u8.ToArray(), data[..4]);
            Assert.Equal(LicenseVault.FormatVersion, data[4]);
            Assert.False(data.AsSpan().IndexOf(License) >= 0, "license must not be stored as plaintext");
        }

        [Fact]
        public void Load_TamperedFile_ThrowsLicenseException()
        {
            LicenseVault.Save(License);
            byte[] data = File.ReadAllBytes(AppPaths.LicenseFile);
            data[^1] ^= 0xFF;
            File.WriteAllBytes(AppPaths.LicenseFile, data);

            Assert.Throws<LicenseException>(() => LicenseVault.Load());
        }

        [Fact]
        public void Load_NotALicenseFile_ThrowsLicenseException()
        {
            File.WriteAllBytes(AppPaths.LicenseFile, "garbage"u8.ToArray());

            Assert.Throws<LicenseException>(() => LicenseVault.Load());
        }

        [Fact]
        public void Load_LegacyV1_MigratesToV2AndDeletesSecretKey()
        {
            WriteLegacyV1(License);

            Assert.Equal(License, LicenseVault.Load());

            Assert.False(File.Exists(AppPaths.LegacySecretKeyFile));
            Assert.Equal(LicenseVault.FormatVersion, File.ReadAllBytes(AppPaths.LicenseFile)[4]);
            Assert.Equal(License, LicenseVault.Load());
        }

        [Fact]
        public void Load_LegacyV1WithoutSecretKey_ThrowsLicenseException()
        {
            WriteLegacyV1(License);
            File.Delete(AppPaths.LegacySecretKeyFile);

            Assert.Throws<LicenseException>(() => LicenseVault.Load());
        }

        [Fact]
        public void Remove_DeletesLicenseAndLegacyKey()
        {
            WriteLegacyV1(License);

            LicenseVault.Remove();

            Assert.False(LicenseVault.IsInstalled);
            Assert.False(LicenseVault.HasLegacyKey);
        }

        /// <summary>เขียนไฟล์แบบที่เวอร์ชันเดิม (v1.0.0) สร้างไว้: secret.key (DPAPI) + license.dat AES-256-GCM</summary>
        private static void WriteLegacyV1(byte[] plain)
        {
            byte[] key = RandomNumberGenerator.GetBytes(32);
            byte[] entropy = Encoding.UTF8.GetBytes("itext.pdfbookmark.filesplit|secret.key|v1");
            Directory.CreateDirectory(AppPaths.DataDirectory);
            File.WriteAllBytes(AppPaths.LegacySecretKeyFile, ProtectedData.Protect(key, entropy, DataProtectionScope.LocalMachine));

            byte[] header = [.. "ITXL"u8, 1];
            byte[] nonce = RandomNumberGenerator.GetBytes(12);
            byte[] tag = new byte[16];
            byte[] cipher = new byte[plain.Length];
            using (var aes = new AesGcm(key, 16))
            {
                aes.Encrypt(nonce, plain, cipher, tag, header);
            }
            File.WriteAllBytes(AppPaths.LicenseFile, [.. header, .. nonce, .. tag, .. cipher]);
        }

        private static void Cleanup()
        {
            File.Delete(AppPaths.LicenseFile);
            File.Delete(AppPaths.LegacySecretKeyFile);
        }
    }
}
