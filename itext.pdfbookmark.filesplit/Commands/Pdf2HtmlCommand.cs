using itext.pdfbookmark.filesplit.Cli;
using itext.pdfbookmark.filesplit.IO;
using itext.pdfbookmark.filesplit.Pdf;

namespace itext.pdfbookmark.filesplit.Commands
{
    public static class Pdf2HtmlCommand
    {
        public static int Run(ParsedArgs args)
        {
            string input = args.GetRequiredFullPath(OptionNames.InputFile);
            string output = args.GetFullPathOrNull(OptionNames.OutputPath) ?? Path.ChangeExtension(input, ".html");

            // ถ้า --output-path เป็นโฟลเดอร์ ให้ใช้ชื่อไฟล์เดียวกับ input
            if (FileUtil.LooksLikeFolder(output))
            {
                output = Path.Combine(output, Path.GetFileNameWithoutExtension(input) + ".html");
            }

            ISet<int>? pages = PageRange.Parse(args.Get("pages"));

            if (!LicenseGuard.TryLoadBeforeProcessing()) return ExitCodes.LicenseError;

            PdfToHtmlConverter.Convert(input, output, pages);
            return ExitCodes.Success;
        }
    }
}
