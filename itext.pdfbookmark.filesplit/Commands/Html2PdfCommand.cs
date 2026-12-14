using itext.pdfbookmark.filesplit.Cli;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Pdf;
using itext.pdfbookmark.filesplit.Pdf.Templating;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Commands
{
    /// <summary>
    /// HTML → PDF ด้วย pdfHTML มี 2 โหมด:
    ///   1) --input-file : แปลงไฟล์ HTML ที่มีอยู่แล้ว (ไฟล์เดียว หรือทั้งโฟลเดอร์)
    ///   2) --template + --data : สร้างเอกสารจำนวนมากจาก template แบบแยก section + ข้อมูล CSV / Excel / JSON
    /// </summary>
    public static class Html2PdfCommand
    {
        private const int MaxFailuresShown = 10;

        public static int Run(ParsedArgs args)
        {
            bool templateMode = args.Get("template") is { Length: > 0 };
            bool fileMode = args.Get(OptionNames.InputFile) is { Length: > 0 };

            if (templateMode == fileMode)
            {
                throw new ArgumentException(Msg.Get("Html2Pdf_ChooseMode"));
            }

            string? fontDir = args.GetFullPathOrNull("font-dir");
            bool systemFonts = args.GetFlag("system-fonts");
            if (fontDir != null && !Directory.Exists(fontDir))
            {
                throw new ArgumentException(Msg.F("Html2Pdf_FontDirMissing", fontDir));
            }
            if (fontDir == null && !systemFonts)
            {
                AppLog.Warn(Msg.Get("Html2Pdf_NoFonts"));
            }

            if (!LicenseGuard.TryLoadBeforeProcessing()) return ExitCodes.LicenseError;

            return templateMode ? RunTemplate(args, fontDir, systemFonts) : RunFiles(args, fontDir, systemFonts);
        }

        // ------------------------------------------------------------------ โหมดแปลงไฟล์ HTML

        private static int RunFiles(ParsedArgs args, string? fontDir, bool systemFonts)
        {
            var options = new HtmlToPdfOptions
            {
                Input = args.GetRequiredFullPath(OptionNames.InputFile),
                Output = args.GetFullPathOrNull(OptionNames.OutputPath),
                FontDirectory = fontDir,
                UseSystemFonts = systemFonts,
                BaseUri = args.GetNonEmpty("base-uri"),
                Bookmarks = args.GetFlag("bookmarks"),
                MaxDegreeOfParallelism = args.GetThreads(),
            };

            var result = HtmlToPdfConverter.Convert(options);

            AppLog.Info(Msg.F("Html2Pdf_Done", result.Succeeded, result.Total, result.Elapsed.TotalSeconds));
            foreach (var (file, error) in result.Failures.Take(MaxFailuresShown))
            {
                AppLog.Error($"{file}: {error}");
            }
            if (result.Failures.Count > MaxFailuresShown)
            {
                AppLog.Error(Msg.F("Common_MoreFilesInLog", result.Failures.Count - MaxFailuresShown));
            }
            return result.Failures.Count == 0 ? ExitCodes.Success : ExitCodes.Error;
        }

        // ------------------------------------------------------------------ โหมด template + data

        private static int RunTemplate(ParsedArgs args, string? fontDir, bool systemFonts)
        {
            var options = new TemplateBatchOptions
            {
                Template = args.GetRequiredFullPath("template"),
                Data = args.GetNonEmpty("data") ?? throw new ArgumentException(Msg.Get("Html2Pdf_NeedData")),
                Detail = args.GetNonEmpty("detail"),
                Key = args.GetNonEmpty("key"),
                DataSorted = args.GetFlag("data-sorted"),
                OutputFolder = args.GetFullPathOrNull(OptionNames.OutputPath) ?? throw new ArgumentException(Msg.Get("Html2Pdf_NeedOutput")),
                FontDirectory = fontDir,
                UseSystemFonts = systemFonts,
                MaxDegreeOfParallelism = args.GetThreads(),
                Limit = args.GetNonEmpty("limit") != null ? args.GetInt("limit", 0, 1, int.MaxValue) : null,
                SaveHtml = args.GetFlag("save-html"),
                DryRun = args.GetFlag("dry-run"),
            };

            TemplateBatchResult result;
            try
            {
                using var cancel = new ConsoleCancellation(Msg.Get("Html2Pdf_CtrlC"));
                result = TemplateBatchRunner.Run(options, cancel.Token);
            }
            catch (InvalidDataException ex)   // template.json / template / ข้อมูล ไม่ถูกต้อง
            {
                AppLog.Error(ex.Message);
                return ExitCodes.InvalidArguments;
            }

            if (options.DryRun)
            {
                AppLog.Info(Msg.F("Html2Pdf_DryRun", result.Total, result.Elapsed.TotalSeconds));
                return result.Total > 0 ? ExitCodes.Success : ExitCodes.Error;
            }

            PrintTemplateSummary(result);

            if (result.Cancelled) return ExitCodes.Cancelled;
            if (result.Total == 0 || result.Failures.Count > 0) return ExitCodes.Error;
            return ExitCodes.Success;
        }

        private static void PrintTemplateSummary(TemplateBatchResult result)
        {
            double seconds = Math.Max(result.Elapsed.TotalSeconds, 0.001);
            AppLog.Info(Msg.Get("Split_SumTitle"));
            AppLog.Info(Msg.F("Html2Pdf_SumTotal", result.Total));
            AppLog.Info(Msg.F("Html2Pdf_SumSucceeded", result.Succeeded));
            AppLog.Info(Msg.F("Html2Pdf_SumFailed", result.Failures.Count));
            AppLog.Info(Msg.F("Html2Pdf_SumElapsed", result.Elapsed, result.Succeeded / seconds));
            foreach (var f in result.Failures.Take(MaxFailuresShown))
            {
                string key = f.Key.Length > 0 ? $" [{f.Key}]" : "";
                AppLog.Error($"#{f.Index} {f.FileName}{key}: {f.Error}");
            }
            if (result.FailureReportFile != null)
            {
                AppLog.Info(Msg.F("Split_FailureReportPath", result.FailureReportFile));
            }
        }
    }
}
