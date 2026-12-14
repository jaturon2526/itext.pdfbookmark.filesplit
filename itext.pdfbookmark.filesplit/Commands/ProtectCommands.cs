using itext.pdfbookmark.filesplit.Cli;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Pdf.Protection;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Commands
{
    public static class EncryptCommand
    {
        public static int Run(ParsedArgs args)
        {
            // --password = ใช้รหัสเดียวกันทั้งเปิดอ่านและ admin
            string? both = PasswordInput.Resolve(args.Get("password"), Msg.Get("Pwd_LabelBoth"), confirm: true);
            string? owner = PasswordInput.Resolve(args.Get("owner-password"), Msg.Get("Pwd_LabelOwner"), confirm: true) ?? both;
            string? user = PasswordInput.Resolve(args.Get("user-password"), Msg.Get("Pwd_LabelUser"), confirm: true) ?? both;
            string? inputPassword = PasswordInput.Resolve(args.Get("input-password"), Msg.Get("Pwd_LabelInput"));
            bool noUserPassword = args.GetFlag("no-user-password");

            if (owner == null && user == null)
            {
                throw new ArgumentException(Msg.Get("Encrypt_NeedPassword"));
            }

            // ค่าเริ่มต้น: ใส่มารหัสเดียว = ใช้รหัสเดียวกันทั้งเปิดอ่านและ admin
            owner ??= user;
            if (noUserPassword)
            {
                user = null;
            }
            else
            {
                user ??= owner;
            }

            if (user != null && user == owner)
            {
                AppLog.Warn(Msg.Get("Encrypt_SamePasswords"));
            }

            var algorithm = (args.Get("algorithm") ?? "aes256").Trim().ToLowerInvariant() switch
            {
                "aes256" or "aes-256" => PdfEncryptionAlgorithm.Aes256,
                "aes128" or "aes-128" => PdfEncryptionAlgorithm.Aes128,
                // RC4 ถูกถอดออก (weak cipher, Sonar S5547) — แจ้งทางเลือกแทนข้อความ "ไม่รองรับ" เฉยๆ
                "rc4" or "rc4-128" or "rc4_128" => throw new ArgumentException(Msg.Get("Encrypt_Rc4Removed")),
                var a => throw new ArgumentException(Msg.F("Encrypt_BadAlgorithm", a)),
            };

            int permissions = PdfPermissions.Parse(args.Get("permissions"));

            if (user == null)
            {
                AppLog.Info(Msg.Get("Encrypt_NoUserPassword"));
            }
            if (algorithm != PdfEncryptionAlgorithm.Aes256 && ((owner ?? "") + (user ?? "")).Any(c => c > 127))
            {
                AppLog.Warn(Msg.Get("Encrypt_NonAsciiPassword"));
            }

            var options = new ProtectOptions
            {
                Mode = ProtectMode.Encrypt,
                Input = args.GetRequiredFullPath(OptionNames.InputFile),
                Output = args.GetFullPathOrNull(OptionNames.OutputPath),
                InputPassword = inputPassword,
                OwnerPassword = owner,
                UserPassword = user,
                Permissions = permissions,
                Algorithm = algorithm,
                EncryptMetadata = !args.GetFlag("no-encrypt-metadata"),
                MaxDegreeOfParallelism = args.GetThreads(),
            };

            AppLog.Info(Msg.F("Encrypt_Permissions", PdfPermissions.Describe(permissions), algorithm));
            return ProtectRunner.Execute(options);
        }
    }

    public static class DecryptCommand
    {
        public static int Run(ParsedArgs args)
        {
            string? password = PasswordInput.Resolve(args.Get("password"), Msg.Get("Pwd_LabelOwner"));

            if (args.GetFlag("info"))
            {
                string input = args.GetRequiredFullPath(OptionNames.InputFile);
                try
                {
                    Console.WriteLine(PdfProtector.Describe(input, password));
                    return ExitCodes.Success;
                }
                catch (iText.Kernel.Exceptions.BadPasswordException)
                {
                    AppLog.Error(Msg.Get("Decrypt_NeedsPassword"));
                    return ExitCodes.InvalidArguments;
                }
            }

            if (password == null)
            {
                throw new ArgumentException(Msg.Get("Decrypt_NeedPassword"));
            }

            var options = new ProtectOptions
            {
                Mode = ProtectMode.Decrypt,
                Input = args.GetRequiredFullPath(OptionNames.InputFile),
                Output = args.GetFullPathOrNull(OptionNames.OutputPath),
                InputPassword = password,
                MaxDegreeOfParallelism = args.GetThreads(),
            };
            return ProtectRunner.Execute(options);
        }
    }

    internal static class ProtectRunner
    {
        private const int MaxFailuresShown = 10;

        public static int Execute(ProtectOptions options)
        {
            if (!LicenseGuard.TryLoadBeforeProcessing()) return ExitCodes.LicenseError;

            var result = PdfProtector.Run(options);
            foreach (var (file, error) in result.Failures.Take(MaxFailuresShown))
            {
                AppLog.Error($"{file}: {error}");
            }
            if (result.Failures.Count > MaxFailuresShown) AppLog.Error(Msg.F("Common_MoreFilesInLog", result.Failures.Count - MaxFailuresShown));

            AppLog.Info(Msg.F("Protect_Done", options.Mode.ToString().ToLowerInvariant(), result.Succeeded, result.Failures.Count, result.Elapsed.TotalSeconds));
            return result.Failures.Count == 0 ? ExitCodes.Success : ExitCodes.Error;
        }
    }
}
