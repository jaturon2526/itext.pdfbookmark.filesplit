using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Security
{
    /// <summary>
    /// อ่าน license.dat รูปแบบเดิม (v1) ที่เข้ารหัส AES-256-GCM ด้วย key ใน secret.key (ห่อด้วย DPAPI LocalMachine)
    /// ใช้เฉพาะตอน migrate ไปเป็น v2 — ไม่มีการสร้าง secret.key ใหม่อีกแล้ว
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal static class LegacyKeyStore
    {
        private const int KeySizeBytes = 32;
        private const int NonceSize = 12;
        private const int TagSize = 16;
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("itext.pdfbookmark.filesplit|secret.key|v1");
        private static readonly byte[] AssociatedData = [.. "ITXL"u8, 1];

        public static byte[] DecryptV1(byte[] data, string keyFile)
        {
            int headerSize = AssociatedData.Length + NonceSize + TagSize;
            if (data.Length < headerSize)
            {
                throw new LicenseException(Msg.Get("Vault_Invalid"));
            }
            if (!File.Exists(keyFile))
            {
                throw new LicenseException(Msg.F("Key_Missing", keyFile));
            }

            byte[] key;
            try
            {
                key = ProtectedData.Unprotect(File.ReadAllBytes(keyFile), Entropy, DataProtectionScope.LocalMachine);
            }
            catch (CryptographicException ex)
            {
                throw new LicenseException(Msg.Get("Key_DecryptFailed"), ex);
            }

            try
            {
                if (key.Length != KeySizeBytes)
                {
                    throw new LicenseException(Msg.Get("Key_DecryptFailed"));
                }

                int pos = AssociatedData.Length;
                var nonce = data.AsSpan(pos, NonceSize); pos += NonceSize;
                var tag = data.AsSpan(pos, TagSize); pos += TagSize;
                var cipher = data.AsSpan(pos);
                byte[] plain = new byte[cipher.Length];

                using var aes = new AesGcm(key, TagSize);
                aes.Decrypt(nonce, cipher, tag, plain, AssociatedData);
                return plain;
            }
            catch (CryptographicException ex)
            {
                throw new LicenseException(Msg.Get("Vault_DecryptFailed"), ex);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }
    }
}
