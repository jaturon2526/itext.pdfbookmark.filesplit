using System.Globalization;
using itext.pdfbookmark.filesplit.Cli;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Localization;
using itext.pdfbookmark.filesplit.Pdf;
using itext.pdfbookmark.filesplit.Pdf.Extraction;
using itext.pdfbookmark.filesplit.Pdf.Redaction;

namespace itext.pdfbookmark.filesplit.Commands
{
    /// <summary>
    /// extract: field values and tables from fixed regions (field file, see <see cref="ExtractFieldFile"/>)
    /// to JSON / CSV / Excel / TXT with our own text reader — no pdf2Data license, Thai text fixed.
    /// </summary>
    public static class ExtractCommand
    {
        internal const string FieldsOption = "fields";
        internal const string ProbeOption = "probe";
        internal const string ProbeRegionOption = "probe-region";
        internal const string RecordByOption = "record-by";
        internal const string FormatOption = "format";
        internal const string UnitsOption = "units";

        private const int MaxFailuresShown = 10;

        /// <summary>--probe with --fields shows at most this many records.</summary>
        internal const int MaxProbeRecords = 20;

        /// <summary>--probe with --fields shows at most this many rows per table and record.</summary>
        internal const int MaxProbeTableRows = 10;

        public static int Run(ParsedArgs args)
        {
            string unit = (args.GetNonEmpty(UnitsOption) ?? "pt").Trim().ToLowerInvariant();
            float scale = RedactionRules.UnitScale(unit);
            string input = args.GetRequiredFullPath(OptionNames.InputFile);
            var definition = args.GetFullPathOrNull(FieldsOption) is { } fieldFile ? ExtractFieldFile.Load(fieldFile, scale) : null;

            if (args.GetNonEmpty(ProbeOption) is { } pages) return RunProbe(args, input, definition, pages, scale, unit);
            if (args.GetNonEmpty(ProbeRegionOption) != null) throw new ArgumentException(Msg.F("Extract_ProbeRegionNeedsProbe", ProbeRegionOption, ProbeOption));

            if (definition is null) throw new ArgumentException(Msg.F("Arg_Required", FieldsOption));
            string output = args.GetFullPathOrNull(OptionNames.OutputPath) ?? throw new ArgumentException(Msg.F("Arg_Required", OptionNames.OutputPath));
            var outputs = ExtractWriters.ResolveOutputs(output, args.GetNonEmpty(FormatOption));

            var options = new ExtractOptions
            {
                Input = input,
                Definition = definition,
                RecordBy = args.GetNonEmpty(RecordByOption),
                MaxDegreeOfParallelism = args.GetThreads(),
            };

            if (!LicenseGuard.TryLoadBeforeProcessing()) return ExitCodes.LicenseError;

            AppLog.Info(Msg.F("Extract_Start", Path.GetFileName(input), definition.FieldNames.Count, definition.Tables.Count,
                options.RecordBy ?? Msg.Get("Extract_OneRecordPerFile")));
            using var cancel = new ConsoleCancellation(Msg.Get("Extract_CtrlC"));
            var result = FieldExtractor.Run(options, cancel.Token);
            if (result.Cancelled)
            {
                AppLog.Warn(Msg.Get("Extract_Cancelled"));
                return ExitCodes.Cancelled;
            }

            foreach (var (format, path) in outputs)
            {
                foreach (var written in ExtractWriters.Write(path, format, definition, result.Records)) AppLog.Info(Msg.F("Extract_Written", written));
            }
            PrintSummary(result, definition);
            return result.Failures.Count == 0 ? ExitCodes.Success : ExitCodes.Error;
        }

        private static void PrintSummary(ExtractResult result, ExtractDefinition definition)
        {
            foreach (var (file, error) in result.Failures.Take(MaxFailuresShown)) AppLog.Error($"{file}: {error}");
            if (result.Failures.Count > MaxFailuresShown) AppLog.Error(Msg.F("Common_MoreFilesInLog", result.Failures.Count - MaxFailuresShown));
            if (result.LeadingPagesSkipped > 0) AppLog.Info(Msg.F("Extract_LeadingSkipped", result.LeadingPagesSkipped));

            // counts only — field values are customer data and never reach the log
            var found = result.FoundPerField(definition.FieldNames.Count);
            for (int i = 0; i < found.Length; i++)
            {
                AppLog.Info(Msg.F("Extract_FieldStat", definition.FieldNames[i], found[i], result.Records.Count));
            }
            var tables = result.TableStats(definition.Tables.Count);
            for (int i = 0; i < tables.Length; i++)
            {
                AppLog.Info(Msg.F("Extract_TableStat", definition.Tables[i].Name, tables[i].Rows, tables[i].EmptyRecords));
            }
            AppLog.Info(Msg.F("Extract_Done", result.Files, result.Records.Count, result.Failures.Count, result.Elapsed.TotalSeconds));
        }

        /// <summary>
        /// --probe without --fields: text lines in field-file form (page:left,top,width,height | text) to copy into a field file;
        /// with --probe-region: every word in that box with its x (to find table column positions).
        /// --probe with --fields: what each field and table reads on the records that start on these pages. Console only, no files.
        /// </summary>
        private static int RunProbe(ParsedArgs args, string input, ExtractDefinition? definition, string pages, float scale, string unit)
        {
            if (!File.Exists(input)) throw new ArgumentException(Msg.F("Extract_ProbeNeedsFile", input));
            var pageSet = PageRange.ParseOrAll(pages);

            if (args.GetNonEmpty(ProbeRegionOption) is { } regionText)
            {
                PrintWords(input, pageSet, TextRegion.Parse(regionText, scale), scale, unit, Console.Out);
                return ExitCodes.Success;
            }

            if (definition is null)
            {
                SplitTextProbe.Print(SplitTextProbe.Run(input, pages, null, null), scale, unit, Console.Out, fieldFileForm: true);
                return ExitCodes.Success;
            }

            var options = new ExtractOptions
            {
                Input = input,
                Definition = definition,
                RecordBy = args.GetNonEmpty(RecordByOption),
                MaxDegreeOfParallelism = args.GetThreads(),
            };
            var result = FieldExtractor.Run(options, CancellationToken.None);
            if (result.Failures.Count > 0) throw new InvalidOperationException(result.Failures[0].Error);

            var records = result.Records.Where(r => PageRange.Contains(pageSet, r.StartPage)).Take(MaxProbeRecords).ToList();
            if (records.Count == 0)
            {
                Console.Out.WriteLine(Msg.Get("Extract_ProbeNoRecords"));
                return ExitCodes.Success;
            }
            PrintProbe(FieldExtractor.ReadRegionTexts(input, definition, records), definition, records, scale, unit, Console.Out);
            return ExitCodes.Success;
        }

        private static void PrintWords(string input, ISet<int>? pages, TextRegion region, float scale, string unit, TextWriter output)
        {
            using var document = PdfDocuments.OpenRead(input);
            var reader = new TableReader(document);
            int total = document.GetNumberOfPages();
            var selected = Enumerable.Range(1, total).Where(p => PageRange.Contains(pages, p)).Take(SplitTextProbe.MaxPages).ToList();
            if (selected.Count == 0) throw new ArgumentException(Msg.F("TextSplit_ProbeNoPages", total));

            foreach (int page in selected)
            {
                output.WriteLine(Msg.F("Extract_ProbeWordsPage", page, unit));
                foreach (var line in reader.Words(page, region))
                {
                    string words = string.Join("  ", line.Words.Select(w => N(w.X / scale) + ":" + w.Text));
                    output.WriteLine($"  {N(line.Top / scale),7} | {words}");
                }
            }
        }

        internal static void PrintProbe(IReadOnlyList<string?[]> regionTexts, ExtractDefinition definition, IReadOnlyList<ExtractRecord> records,
            float scale, string unit, TextWriter output)
        {
            for (int r = 0; r < records.Count; r++)
            {
                var record = records[r];
                output.WriteLine(Msg.F("Extract_ProbeRecord", record.Record, record.StartPage, record.EndPage));
                for (int i = 0; i < definition.FieldNames.Count; i++)
                {
                    var hit = record.Hits.Count > i ? record.Hits[i] : null;
                    var field = definition.Fields[hit?.Line ?? definition.FieldIndex.ToList().IndexOf(i)];
                    string box = string.Create(CultureInfo.InvariantCulture,
                        $"{N(field.Region.Left / scale)},{N(field.Region.Top / scale)},{N(field.Region.Width / scale)},{N(field.Region.Height / scale)}");
                    string where = hit is { } h ? h.Page.ToString(CultureInfo.InvariantCulture) : field.Pages.ToString();
                    output.WriteLine(Msg.F("Extract_ProbeField", definition.FieldNames[i], where, box, unit, record.Values[i] ?? Msg.Get("TextSplit_ProbeNoValue")));

                    string region = ExtractField.CollapseWhitespace(regionTexts[r][i]);
                    if (!string.Equals(region, record.Values[i] ?? "", StringComparison.Ordinal))
                    {
                        output.WriteLine(Msg.F("Extract_ProbeRegion", region.Length == 0 ? Msg.Get("Extract_ProbeEmptyRegion") : region));
                    }
                }

                for (int t = 0; t < definition.Tables.Count && t < record.Tables.Count; t++)
                {
                    var rows = record.Tables[t];
                    output.WriteLine(Msg.F("Extract_ProbeTable", definition.Tables[t].Name, rows.Count, string.Join(" | ", definition.Tables[t].Columns)));
                    foreach (var row in rows.Take(MaxProbeTableRows))
                    {
                        output.WriteLine($"      [{row.Page}] " + string.Join(" | ", row.Cells.Select(c => c ?? "")));
                    }
                    if (rows.Count > MaxProbeTableRows) output.WriteLine(Msg.F("Extract_ProbeMoreRows", rows.Count - MaxProbeTableRows));
                }
            }
        }

        private static string N(float value) => value.ToString("0.#", CultureInfo.InvariantCulture);
    }
}
