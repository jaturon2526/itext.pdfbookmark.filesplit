using System.Diagnostics;
using System.Globalization;
using System.Text;
using iText.Kernel.Exceptions;
using iText.Kernel.Pdf;
using itext.pdfbookmark.filesplit.IO;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf.Protection
{
    public enum ProtectMode { Encrypt, Decrypt }

    public sealed class ProtectOptions
    {
        public required ProtectMode Mode { get; init; }
        public required string Input { get; init; }
        public string? Output { get; init; }

        /// <summary>รหัสเปิดไฟล์ต้นฉบับ (ถ้าต้นฉบับเข้ารหัสอยู่) — decrypt ต้องเป็นรหัส owner</summary>
        public string? InputPassword { get; init; }

        // ---- encrypt ----
        /// <summary>รหัสผู้ใช้ (เปิดอ่าน) — null/ว่าง = เปิดได้โดยไม่ต้องใส่รหัส แต่ยังถูกจำกัดสิทธิ์</summary>
        public string? UserPassword { get; init; }

        /// <summary>รหัส owner/admin (เปลี่ยนสิทธิ์/ปลดล็อก) — null = สุ่ม (ไม่มีใครปลดล็อกได้)</summary>
        public string? OwnerPassword { get; init; }

        public int Permissions { get; init; }
        public PdfEncryptionAlgorithm Algorithm { get; init; } = PdfEncryptionAlgorithm.Aes256;
        public bool EncryptMetadata { get; init; } = true;

        public int MaxDegreeOfParallelism { get; init; } = Environment.ProcessorCount;
    }

    public enum PdfEncryptionAlgorithm { Aes256, Aes128 }

    public sealed record ProtectResult(int Succeeded, IReadOnlyList<(string File, string Error)> Failures, TimeSpan Elapsed);

    /// <summary>ใส่ / ถอดรหัสผ่าน PDF ด้วย iText standard security handler</summary>
    public static class PdfProtector
    {
        public static ProtectResult Run(ProtectOptions options, CancellationToken cancellationToken = default)
        {
            var stopwatch = Stopwatch.StartNew();
            string suffix = options.Mode == ProtectMode.Encrypt ? "_encrypted" : "_decrypted";
            var jobs = PdfBatch.BuildJobs(options.Input, options.Output, suffix);
            AppLog.Info(Msg.F("Protect_FileCount", options.Mode.ToString().ToLowerInvariant(), jobs.Count));

            int succeeded = 0;
            var failures = PdfBatch.RunFileJobs(jobs, options.MaxDegreeOfParallelism, options.Mode.ToString(), job =>
            {
                if (options.Mode == ProtectMode.Encrypt) Encrypt(job.Input, job.Output, options);
                else Decrypt(job.Input, job.Output, options);
                Interlocked.Increment(ref succeeded);
                AppLog.FileOnlyInfo($"{options.Mode}: {job.Input} → {job.Output}");
            }, cancellationToken);

            return new ProtectResult(succeeded, failures, stopwatch.Elapsed);
        }

        private static void Encrypt(string input, string output, ProtectOptions options)
        {
            int algorithm = options.Algorithm switch
            {
                PdfEncryptionAlgorithm.Aes256 => EncryptionConstants.ENCRYPTION_AES_256,
                PdfEncryptionAlgorithm.Aes128 => EncryptionConstants.ENCRYPTION_AES_128,
                _ => throw new ArgumentOutOfRangeException(nameof(options), options.Algorithm, null),
            };
            if (!options.EncryptMetadata) algorithm |= EncryptionConstants.DO_NOT_ENCRYPT_METADATA;

            var writerProperties = new WriterProperties().SetStandardEncryption(
                Bytes(options.UserPassword),
                Bytes(options.OwnerPassword),
                options.Permissions,
                algorithm);

            FileUtil.EnsureParentFolder(output);
            try
            {
                using var document = PdfDocuments.OpenStamping(input, output, ReaderPropertiesFor(options.InputPassword), writerProperties);
            }
            catch (BadPasswordException ex)
            {
                throw new BadPasswordException(Msg.Get("Protect_SourceEncrypted"), ex);
            }
        }

        private static void Decrypt(string input, string output, ProtectOptions options)
        {
            // ต้องเปิดด้วยรหัส owner — ไม่ใช้ unethical reading เพื่อข้ามสิทธิ์ของเจ้าของเอกสาร
            FileUtil.EnsureParentFolder(output);
            try
            {
                using var document = PdfDocuments.OpenStamping(input, output, ReaderPropertiesFor(options.InputPassword));   // writer ไม่มี encryption = ถอดรหัส
                if (!document.GetReader().IsEncrypted())
                {
                    AppLog.FileOnlyWarn(Msg.F("Protect_NotEncrypted", input));
                }
            }
            catch (BadPasswordException ex)
            {
                throw new BadPasswordException(Msg.Get("Protect_WrongPassword"), ex);
            }
        }

        /// <summary>ข้อมูลการเข้ารหัสของไฟล์ (สำหรับ decrypt --info)</summary>
        public static string Describe(string input, string? password)
        {
            using var document = PdfDocuments.OpenRead(input, ReaderPropertiesFor(password));
            var reader = document.GetReader();

            var sb = new StringBuilder();
            sb.AppendLine(Msg.F("Info_File", input));
            sb.AppendLine(Msg.F("Info_Pages", document.GetNumberOfPages()));
            if (!reader.IsEncrypted())
            {
                sb.Append(Msg.Get("Info_NotEncrypted"));
                return sb.ToString();
            }

            // 3 บิตล่าง = วิธีเข้ารหัส (บิตอื่นเป็น flag เช่น DO_NOT_ENCRYPT_METADATA) — iText 7.2 ไม่มีค่าคงที่ mask ให้
            const int EncryptionAlgorithmMask = 0x07;
            int mode = reader.GetCryptoMode() & EncryptionAlgorithmMask;
            string algorithm = mode switch
            {
                EncryptionConstants.ENCRYPTION_AES_256 => "AES-256",
                EncryptionConstants.ENCRYPTION_AES_128 => "AES-128",
                EncryptionConstants.STANDARD_ENCRYPTION_128 => "RC4-128",
                EncryptionConstants.STANDARD_ENCRYPTION_40 => "RC4-40",
                _ => Msg.F("Info_OtherAlgorithm", mode),
            };
            sb.AppendLine(Msg.F("Info_Encryption", algorithm));
            sb.AppendLine(Msg.F("Info_OpenedWith", Msg.Get(reader.IsOpenedWithFullPermission() ? "Info_FullPermission" : "Info_LimitedPermission")));
            sb.Append(Msg.F("Info_Permissions", PdfPermissions.Describe((int)reader.GetPermissions())));
            return sb.ToString();
        }

        private static ReaderProperties ReaderPropertiesFor(string? password)
        {
            var properties = new ReaderProperties();
            if (!string.IsNullOrEmpty(password)) properties.SetPassword(Bytes(password));
            return properties;
        }

        private static byte[]? Bytes(string? password) =>
            string.IsNullOrEmpty(password) ? null : Encoding.UTF8.GetBytes(password);
    }

    /// <summary>ชื่อสิทธิ์ที่ใช้ใน --permissions ↔ ค่าคงที่ของ iText</summary>
    public static class PdfPermissions
    {
        public static readonly IReadOnlyList<(string Name, int Value, string Description)> All =
        [
            ("print", EncryptionConstants.ALLOW_PRINTING, Msg.Get("Perm_Print")),
            ("print-low", EncryptionConstants.ALLOW_DEGRADED_PRINTING, Msg.Get("Perm_PrintLow")),
            ("copy", EncryptionConstants.ALLOW_COPY, Msg.Get("Perm_Copy")),
            ("modify", EncryptionConstants.ALLOW_MODIFY_CONTENTS, Msg.Get("Perm_Modify")),
            ("annotate", EncryptionConstants.ALLOW_MODIFY_ANNOTATIONS, Msg.Get("Perm_Annotate")),
            ("fill-form", EncryptionConstants.ALLOW_FILL_IN, Msg.Get("Perm_FillForm")),
            ("screen-reader", EncryptionConstants.ALLOW_SCREENREADERS, Msg.Get("Perm_ScreenReader")),
            ("assemble", EncryptionConstants.ALLOW_ASSEMBLY, Msg.Get("Perm_Assemble")),
        ];

        /// <summary>"print,copy" / "all" / "none"</summary>
        public static int Parse(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0;

            int value = 0;
            foreach (string name in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                switch (name.ToLowerInvariant())
                {
                    case "none":
                        break;
                    case "all":
                        value |= All.Aggregate(0, (acc, p) => acc | p.Value);
                        break;
                    default:
                        var match = All.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                        if (match.Name == null)
                        {
                            throw new ArgumentException(Msg.F("Perm_Unknown", name, string.Join(", ", All.Select(p => p.Name))));
                        }
                        value |= match.Value;
                        break;
                }
            }
            return value;
        }

        public static string Describe(int permissions)
        {
            // ALLOW_PRINTING รวมบิตของ degraded printing ด้วย → ตรวจแบบครบทุกบิต
            var names = All.Where(p => (permissions & p.Value) == p.Value).Select(p => p.Name).ToList();
            if (names.Contains("print")) names.Remove("print-low");
            return names.Count == 0 ? Msg.Get("Perm_None") : string.Join(", ", names);
        }
    }
}
