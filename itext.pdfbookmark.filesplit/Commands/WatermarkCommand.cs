using System.Globalization;
using itext.pdfbookmark.filesplit.Cli;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Pdf;
using itext.pdfbookmark.filesplit.Pdf.Redaction;
using itext.pdfbookmark.filesplit.Pdf.Watermark;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Commands
{
    public static class WatermarkCommand
    {
        private const int MaxFailuresShown = 10;
        private const string OverwriteOption = "overwrite";

        public static int Run(ParsedArgs args)
        {
            string text = args.GetNonEmpty("text") is { } t
                ? t.Replace("\\n", "\n", StringComparison.Ordinal)
                : throw new ArgumentException(Msg.Get("Watermark_NeedText"));

            string? fontFile = ResolveFontFile(args);

            var color = args.Get("color") is { Length: > 0 } c
                ? RedactionRules.ParseColor(c) ?? throw new ArgumentException(Msg.Get("Watermark_ColorNone"))
                : new iText.Kernel.Colors.DeviceRgb(0x99, 0x99, 0x99);

            var pages = PageRange.ParseOrAll(args.Get("pages"));

            var options = new WatermarkOptions
            {
                Input = args.GetRequiredFullPath(OptionNames.InputFile),
                Output = args.GetFullPathOrNull(OptionNames.OutputPath),
                Text = text,
                FontFile = fontFile,
                FontSize = args.GetFloat("font-size", 60, 1, 1000),
                Color = color,
                Opacity = args.GetFloat("opacity", 0.3f, 0, 1),
                Rotation = args.GetFloat("rotation", 45, -360, 360),
                Position = args.Get("position") ?? "center",
                Margin = args.GetFloat("margin", 36, 0, 1000),
                TileGap = args.GetFloat("tile-gap", 80, 0, 2000),
                Behind = args.GetFlag("behind"),
                Pages = pages,
                FilePattern = args.GetNonEmpty(OptionNames.FilePattern),
                Recursive = args.GetFlag(OptionNames.Recursive),
                Overwrite = args.GetFlag(OverwriteOption),
                MaxDegreeOfParallelism = args.GetThreads(),
            };

            if (File.Exists(options.Input) && (options.FilePattern != null || options.Recursive))
            {
                AppLog.Warn(Msg.F("Watermark_FolderOnlyOptions", OptionNames.FilePattern, OptionNames.Recursive));
            }

            if (!LicenseGuard.TryLoadBeforeProcessing()) return ExitCodes.LicenseError;

            // Ctrl+C = ไม่เริ่มไฟล์ใหม่ รอไฟล์ที่กำลังทำให้เสร็จ แล้วสรุปผล
            using var cancel = new ConsoleCancellation(Msg.Get("Watermark_CtrlC"));
            var result = PdfWatermarker.Run(options, cancel.Token);
            PrintSummary(result);

            if (result.Cancelled) return ExitCodes.Cancelled;
            return result.Failures.Count == 0 ? ExitCodes.Success : ExitCodes.Error;
        }

        private static void PrintSummary(WatermarkResult result)
        {
            foreach (var f in result.Failures.Take(MaxFailuresShown)) AppLog.Error($"{f.File}: {f.Error}");
            if (result.Failures.Count > MaxFailuresShown)
            {
                AppLog.Error(Msg.F("Common_MoreFilesInLog", result.Failures.Count - MaxFailuresShown));
            }

            AppLog.Info(Msg.F("Watermark_Done", result.Succeeded, result.PagesStamped, result.Failures.Count, result.Elapsed.TotalSeconds));
            if (result.SkippedExisting > 0) AppLog.Warn(Msg.F("Watermark_SkippedExisting", result.SkippedExisting));
            if (result.Cancelled) AppLog.Warn(Msg.F("Watermark_Cancelled", result.NotStarted));
            if (result.ReportFile != null) AppLog.Info(Msg.F("Split_FailureReportPath", result.ReportFile));
        }

        /// <summary>--font-file (รองรับ "ไฟล์.ttc,0" = ตัวที่เท่าไรในไฟล์ .ttc) หรือ --font (ชื่อฟอนต์ในเครื่อง)</summary>
        private static string? ResolveFontFile(ParsedArgs args)
        {
            if (args.GetNonEmpty("font-file") is { } raw)
            {
                int comma = raw.LastIndexOf(',');
                bool hasIndex = comma > 0 && int.TryParse(raw[(comma + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out _);
                return hasIndex ? Path.GetFullPath(raw[..comma]) + raw[comma..] : Path.GetFullPath(raw);
            }

            if (args.GetNonEmpty("font") is { } fontName)
            {
                var found = SystemFonts.Find(fontName);
                AppLog.Info(Msg.F("Watermark_UsingFont", found.FontName, found.Path));
                return found.Path;
            }
            return null;
        }
    }
}
