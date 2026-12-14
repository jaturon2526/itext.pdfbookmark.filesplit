using itext.pdfbookmark.filesplit.Cli;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Security;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Commands
{
    public static class InstallLicenseCommand
    {
        public static int Run(ParsedArgs args)
        {
            if (!OperatingSystem.IsWindows())
            {
                AppLog.Error(Msg.Get("License_DpapiWindowsOnly"));
                return ExitCodes.LicenseError;
            }

            try
            {
                if (args.GetFlag("status"))
                {
                    LicenseService.PrintStatus();
                    return ExitCodes.Success;
                }

                if (args.GetFlag("remove"))
                {
                    LicenseService.Remove();
                    return ExitCodes.Success;
                }

                string file = args.Get("file") is { Length: > 0 } f
                    ? f
                    : throw new ArgumentException(Msg.Get("InstallLicense_NeedFile"));

                LicenseService.Install(Path.GetFullPath(file), verify: !args.GetFlag("skip-verify"));
                return ExitCodes.Success;
            }
            catch (LicenseException ex)
            {
                AppLog.Error(ex.Message, ex);
                return ExitCodes.LicenseError;
            }
        }
    }
}
