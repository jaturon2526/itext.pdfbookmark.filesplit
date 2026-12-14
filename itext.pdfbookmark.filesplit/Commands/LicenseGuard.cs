using itext.pdfbookmark.filesplit.Cli;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Security;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Commands
{
    internal static class LicenseGuard
    {
        /// <summary>
        /// โหลด license ก่อนใช้งาน iText; ถ้ายังไม่ติดตั้งจะเตือนแล้วทำงานต่อ (โหมด AGPL)
        /// </summary>
        /// <returns><c>true</c> = ทำงานต่อได้, <c>false</c> = license เสีย (แสดง error แล้ว ให้คืน <see cref="ExitCodes.LicenseError"/>)</returns>
        public static bool TryLoadBeforeProcessing()
        {
            if (!OperatingSystem.IsWindows())
            {
                AppLog.Warn(Msg.Get("License_WindowsOnly"));
                return true;
            }

            try
            {
                if (!LicenseService.LoadInstalledLicense())
                {
                    AppLog.Warn(Msg.Get("License_NotInstalled"));
                }
                return true;
            }
            catch (LicenseException ex)
            {
                AppLog.Error(ex.Message, ex);
                return false;
            }
        }
    }
}
