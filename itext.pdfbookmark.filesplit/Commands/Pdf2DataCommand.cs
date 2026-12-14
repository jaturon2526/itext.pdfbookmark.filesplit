using itext.pdfbookmark.filesplit.Cli;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Pdf.Extraction;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Commands
{
    public static class Pdf2DataCommand
    {
        private const int MaxFilesShown = 20;
        private const int MaxFailuresShown = 10;

        internal const string ProbeOption = "probe";
        private const string TemplateOption = "template";
        private const string UnitsOption = "units";

        public static int Run(ParsedArgs args)
        {
            if (args.GetNonEmpty(ProbeOption) is { } probePages) return RunProbe(args, probePages);

            var options = new Pdf2DataOptions
            {
                Template = args.GetRequiredFullPath(TemplateOption),
                Input = args.GetRequiredFullPath(OptionNames.InputFile),
                Output = args.GetFullPathOrNull(OptionNames.OutputPath),
                Format = ParseFormat(args.Get("format")),
                SummaryFile = args.GetFullPathOrNull("summary"),
                MaxDegreeOfParallelism = args.GetThreads(),
            };

            if (!LicenseGuard.TryLoadBeforeProcessing()) return ExitCodes.LicenseError;

            var result = Pdf2DataRunner.Run(options);
            PrintResult(result);
            return result.Failures.Count == 0 ? ExitCodes.Success : ExitCodes.Error;
        }

        /// <summary>
        /// --probe: without --template = text lines with coordinates (no license, like split/redact --probe);
        /// with --template = what each template field captures on these pages (license needed, whole file is read).
        /// Writes no JSON/XML; values go to the console only.
        /// </summary>
        private static int RunProbe(ParsedArgs args, string pages)
        {
            string input = args.GetRequiredFullPath(OptionNames.InputFile);
            if (!File.Exists(input)) throw new ArgumentException(Msg.F("Pdf2Data_ProbeNeedsFile", input));

            string unit = (args.GetNonEmpty(UnitsOption) ?? "pt").Trim().ToLowerInvariant();
            float scale = Pdf.Redaction.RedactionRules.UnitScale(unit);
            _ = Pdf.PageRange.ParseOrAll(pages);   // validate before any heavy work ("all" / "*" = every page)

            if (args.GetFullPathOrNull(TemplateOption) is not { } template)
            {
                Pdf.SplitTextProbe.Print(Pdf.SplitTextProbe.Run(input, pages, null, null), scale, unit, Console.Out);
                return ExitCodes.Success;
            }

            if (!LicenseGuard.TryLoadBeforeProcessing()) return ExitCodes.LicenseError;
            AppLog.Info(Msg.F("Pdf2Data_ProbeReading", Path.GetFileName(input), Path.GetFileName(template)));
            Pdf2DataProbePrinter.Print(Pdf2DataProbe.Run(template, input), pages, scale, unit, Console.Out);
            return ExitCodes.Success;
        }

        private static Pdf2DataFormat ParseFormat(string? text) => (text ?? "json").Trim().ToLowerInvariant() switch
        {
            "json" => Pdf2DataFormat.Json,
            "xml" => Pdf2DataFormat.Xml,
            "both" or "all" => Pdf2DataFormat.Both,
            var f => throw new ArgumentException(Msg.F("Pdf2Data_BadFormat", f)),
        };

        private static void PrintResult(Pdf2DataResult result)
        {
            foreach (var f in result.Files.Take(MaxFilesShown))
            {
                AppLog.Info(DescribeFile(f));
            }
            if (result.Files.Count > MaxFilesShown) AppLog.Info(Msg.F("Pdf2Data_MoreFiles", result.Files.Count - MaxFilesShown));
            foreach (var (file, error) in result.Failures.Take(MaxFailuresShown)) AppLog.Error($"{file}: {error}");

            int withErrors = result.Files.Count(f => f.Errors > 0);
            AppLog.Info(Msg.F("Pdf2Data_Done", result.Files.Count, Msg.F("Pdf2Data_FieldErrors", withErrors), result.Failures.Count, result.Elapsed.TotalSeconds));
        }

        private static string DescribeFile(Pdf2DataFileResult f)
        {
            string outputs = string.Join(", ", f.Outputs.Select(Path.GetFileName));
            string status = Msg.Get("Pdf2Data_StatusOk");
            if (f.Errors > 0) status = Msg.Get("Pdf2Data_StatusError");
            else if (f.Warnings > 0) status = Msg.Get("Pdf2Data_StatusWarning");
            return Msg.F("Pdf2Data_FileLine", Path.GetFileName(f.Input), status, f.Correct, f.Warnings, f.Errors, outputs);
        }
    }
}
