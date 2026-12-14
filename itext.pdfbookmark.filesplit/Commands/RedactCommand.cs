using System.Globalization;
using System.Text;
using itext.pdfbookmark.filesplit.Cli;
using itext.pdfbookmark.filesplit.Pdf;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Pdf.Redaction;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Commands
{
    /// <summary>
    /// เซ็นเซอร์ข้อมูลใน PDF ด้วย pdfSweep: (1) ระบุพื้นที่  (2) regex / preset — ใช้ร่วมกันได้
    /// </summary>
    public static class RedactCommand
    {
        private const int MaxFilesShown = 20;
        private const int MaxFailuresShown = 10;

        internal const string ProbeOption = "probe";

        public static int Run(ParsedArgs args)
        {
            if (args.GetNonEmpty(ProbeOption) is { } probePages) return RunProbe(args, probePages);

            float scale = RedactionRules.UnitScale(args.Get("units"));
            var color = args.GetNonEmpty("color") is { } c ? RedactionRules.ParseColor(c) : iText.Kernel.Colors.ColorConstants.BLACK;
            var rules = BuildRules(args, scale, color);

            var options = new RedactOptions
            {
                Input = args.GetRequiredFullPath(OptionNames.InputFile),
                Output = args.GetFullPathOrNull(OptionNames.OutputPath),
                Rules = rules,
                Color = color,
                Preview = args.GetFlag("preview"),
                ListOnly = args.GetFlag("list"),
                PreviewPages = PageRange.ParseOrAll(args.Get("preview-pages") ?? "1"),   // ค่าเริ่มต้น = หน้า 1
                CollectText = args.GetFlag("list") || args.GetNonEmpty("report") != null,
                MaxDegreeOfParallelism = args.GetThreads(),
            };

            if (!LicenseGuard.TryLoadBeforeProcessing()) return ExitCodes.LicenseError;

            if (options.ListOnly && options.Preview)
            {
                throw new ArgumentException(Msg.Get("Redact_ListPreviewConflict"));
            }

            var result = PdfRedactor.Run(options);

            string unit = (args.Get("units") ?? "pt").Trim().ToLowerInvariant();
            if (options.ListOnly) PrintItems(result, scale, unit);
            if (args.GetFullPathOrNull("report") is { } report) WriteReport(report, result, scale, unit);

            PrintSummary(result, options, args.Get("preview-pages"));
            return result.Failures.Count == 0 ? ExitCodes.Success : ExitCodes.Error;
        }

        /// <summary>
        /// --probe: show each text line with its coordinates (in --units, ready for --area) and, when --regex /
        /// --regex-file / --preset are given, the matches on each page. No output file, no license needed.
        /// Matched text is shown on the console only (never logged) because it is the data to be redacted.
        /// </summary>
        private static int RunProbe(ParsedArgs args, string pages)
        {
            string input = args.GetRequiredFullPath(OptionNames.InputFile);
            if (!File.Exists(input)) throw new ArgumentException(Msg.F("Redact_ProbeNeedsFile", input));

            string unit = (args.GetNonEmpty("units") ?? "pt").Trim().ToLowerInvariant();
            float scale = RedactionRules.UnitScale(unit);
            var rules = new RedactionRules();
            bool ignoreCase = args.GetFlag("ignore-case");
            if (args.GetNonEmpty("regex") is { } regex) rules.AddPattern("--regex", regex, ignoreCase);
            if (args.GetFullPathOrNull("regex-file") is { } regexFile) rules.AddPatternFile(regexFile, ignoreCase);
            if (args.GetNonEmpty("preset") is { } preset) rules.AddPresets(preset, ignoreCase);

            var result = SplitTextProbe.Run(input, pages, null, null);
            if (rules.Patterns.Count == 0)
            {
                SplitTextProbe.Print(result, scale, unit, Console.Out);
                return ExitCodes.Success;
            }

            using var document = PdfDocuments.OpenRead(input);
            foreach (var page in result)
            {
                SplitTextProbe.Print([page], scale, unit, Console.Out);
                var pdfPage = document.GetPage(page.Page);
                var crop = pdfPage.GetCropBox();
                int found = 0;
                foreach (var (name, pattern) in rules.Patterns)
                {
                    foreach (var match in NormalizedRegexCleanupStrategy.FindOnPage(pdfPage, pattern))
                    {
                        found++;
                        var box = match.Box;
                        string area = $"{page.Page}:{N((box.GetLeft() - crop.GetLeft()) / scale)},{N((crop.GetTop() - box.GetTop()) / scale)},{N(box.GetWidth() / scale)},{N(box.GetHeight() / scale)}";
                        Console.WriteLine(Msg.F("Redact_ProbeMatch", name, match.Text.ReplaceLineEndings(" "), area, unit));
                    }
                }
                if (found == 0) Console.WriteLine(Msg.Get("Redact_ProbeNoMatch"));
            }
            return ExitCodes.Success;
        }

        /// <summary>รวมกฎจาก --area, --area-file, --regex, --regex-file, --preset (ใช้ร่วมกันได้)</summary>
        private static RedactionRules BuildRules(ParsedArgs args, float scale, iText.Kernel.Colors.Color? color)
        {
            bool ignoreCase = args.GetFlag("ignore-case");
            var rules = new RedactionRules();
            if (args.GetNonEmpty("area") is { } area) rules.AddInlineAreas(area, scale, color);
            if (args.GetFullPathOrNull("area-file") is { } areaFile) rules.AddAreaFile(areaFile, scale, color);
            if (args.GetNonEmpty("regex") is { } regex) rules.AddPattern("--regex", regex, ignoreCase);
            if (args.GetFullPathOrNull("regex-file") is { } regexFile) rules.AddPatternFile(regexFile, ignoreCase);
            if (args.GetNonEmpty("preset") is { } preset) rules.AddPresets(preset, ignoreCase);

            if (rules.IsEmpty)
            {
                throw new ArgumentException(Msg.Get("Redact_NoRules"));
            }
            return rules;
        }

        private static void PrintSummary(RedactResult result, RedactOptions options, string? previewPagesText)
        {
            foreach (var f in result.Files.Take(MaxFilesShown))
            {
                AppLog.Info(Msg.F("Redact_FileResult", Path.GetFileName(f.Output), f.AreaCount, f.MatchCount, f.Pages));
            }
            if (result.Files.Count > MaxFilesShown) AppLog.Info(Msg.F("Common_MoreFilesInLog", result.Files.Count - MaxFilesShown));

            int noMatch = result.Files.Count(f => f.AreaCount == 0 && f.MatchCount == 0);
            if (noMatch > 0) AppLog.Warn(Msg.F("Redact_NoMatch", noMatch));

            foreach (var (file, error) in result.Failures.Take(MaxFailuresShown)) AppLog.Error($"{file}: {error}");

            AppLog.Info(Msg.F("Redact_Done", PdfRedactor.ModeName(options), result.Files.Count, result.Failures.Count, result.Elapsed.TotalSeconds));
            if (options.Preview) AppLog.Info(Msg.Get("Redact_PreviewLegend"));

            if (options.ListOnly || options.Preview)
            {
                string scopeText = options.PreviewPages == null ? Msg.Get("Redact_AllPages") : Msg.F("Redact_Pages", previewPagesText ?? "1");
                AppLog.Info(Msg.F("Redact_Scope", scopeText));
            }
            if (options.ListOnly) AppLog.Info(Msg.Get("Redact_ListNoChange"));
        }

        private const int MaxConsoleItems = 500;

        /// <summary>แสดงข้อความที่จะถูกปิดบน console (ไม่เขียนลง log เพราะเป็นข้อมูลลับ)</summary>
        private static void PrintItems(RedactResult result, float scale, string unit)
        {
            int shown = 0;
            int total = result.Files.Sum(f => f.Items.Count);
            Console.WriteLine();
            Console.WriteLine(Msg.Get("Redact_ListTitle"));

            foreach (var file in result.Files)
            {
                if (file.Items.Count == 0) continue;
                Console.WriteLine(Msg.F("Redact_ListFile", file.Input, file.Items.Count));
                foreach (var item in file.Items)
                {
                    if (shown++ >= MaxConsoleItems) break;
                    string text = item.Text.Length == 0 ? Msg.Get("Redact_NoText") : $"\"{item.Text.Replace("\n", " ⏎ ", StringComparison.Ordinal)}\"";
                    Console.WriteLine(Msg.F("Redact_ListItem", item.Page, Label(item), Box(item, scale, unit), text));
                }
                if (shown >= MaxConsoleItems) break;
            }

            if (total > MaxConsoleItems)
            {
                Console.WriteLine(Msg.F("Redact_ListTruncated", MaxConsoleItems, total));
            }
            if (total == 0)
            {
                Console.WriteLine(Msg.Get("Redact_ListNone"));
            }
            Console.WriteLine();
        }

        private static void WriteReport(string path, RedactResult result, float scale, string unit)
        {
            string? folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

            var sb = new StringBuilder("File,Page,Type,Rule,Left,Top,Width,Height,Unit,Text").AppendLine();
            foreach (var item in result.Files.SelectMany(f => f.Items))
            {
                sb.Append(SplitIndexFile.Quote(item.File)).Append(',')
                  .Append(item.Page).Append(',')
                  .Append(item.Type).Append(',')
                  .Append(SplitIndexFile.Quote(item.Rule)).Append(',')
                  .Append(N(item.Left / scale)).Append(',')
                  .Append(N(item.Top / scale)).Append(',')
                  .Append(N(item.Width / scale)).Append(',')
                  .Append(N(item.Height / scale)).Append(',')
                  .Append(unit).Append(',')
                  .Append(SplitIndexFile.Quote(item.Text.Replace("\n", " / ", StringComparison.Ordinal))).AppendLine();
            }

            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            AppLog.Info(Msg.F("Redact_ReportWritten", path));
            AppLog.Warn(Msg.Get("Redact_ReportSensitive"));
        }

        private static string Label(RedactItem item) => item.Type == "area" ? Msg.F("Redact_LabelArea", item.Rule) : $"regex [{item.Rule}]";

        private static string Box(RedactItem item, float scale, string unit) =>
            $"@ {N(item.Left / scale)},{N(item.Top / scale)} {N(item.Width / scale)}x{N(item.Height / scale)} {unit}";

        private static string N(float value) => value.ToString("0.#", CultureInfo.InvariantCulture);
    }
}
