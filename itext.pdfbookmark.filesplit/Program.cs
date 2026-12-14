using System.Text;
using itext.pdfbookmark.filesplit.Cli;
using itext.pdfbookmark.filesplit.Config;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

            // --lang ต้องอ่านก่อนทุกอย่าง (รวมถึง CommandCatalog ที่สร้างคำอธิบาย option ตอนโหลด)
            try
            {
                args = Lang.Apply(args);
            }
            catch (ArgumentException ex)
            {
                Console.Error.WriteLine(ex.Message);
                return ExitCodes.InvalidArguments;
            }

            AppLog.Initialize(AppConfig.Load().ResolveLogDirectory());
            try
            {
                // ไม่มี argument = เปิดเมนู, มี argument = รันคำสั่งทันที (ใช้กับ script / scheduler)
                return args.Length == 0
                    ? InteractiveMenu.Run()
                    : CommandRunner.Run(args);
            }
            finally
            {
                AppLog.Shutdown();
            }
        }
    }
}
