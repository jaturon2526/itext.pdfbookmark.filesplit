using itext.pdfbookmark.filesplit.Cli;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Pdf;
using itext.pdfbookmark.filesplit.Pdf.Redaction;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Commands
{
    public static class SplitPdfCommand
    {
        private const int MaxFailuresShown = 10;
        private const string FilePatternOption = OptionNames.FilePattern;
        private const string RecursiveOption = OptionNames.Recursive;
        private const string PdfVersionOption = "pdf-version";
        private const string FlatOption = "flat";
        private const string DeleteSourceOption = "delete-source";
        private const string MoveSourceOption = "move-source-to";
        internal const string SplitByOption = "split-by";
        internal const string RegionOption = "region";
        internal const string UnitsOption = "units";
        internal const string MatchOption = "match";
        internal const string StripOption = "strip";
        internal const string GroupOnOption = "group-on";
        internal const string ProbeOption = "probe";
        private const string IndexFileOption = "index-file";

        public static int Run(ParsedArgs args)
        {
            if (args.GetNonEmpty(ProbeOption) is { } probePages) return RunProbe(args, probePages);

            var options = BuildOptions(args);
            bool folderMode = Directory.Exists(options.InputFile);
            bool nextToSource = args.GetNonEmpty(OptionNames.OutputPath) == null;
            var disposal = BuildDisposal(args, options);
            var layout = SplitOutputLayout.PerSource;
            if (folderMode)
            {
                layout = ResolveLayout(args.GetFlag(FlatOption), nextToSource);
                ValidateFolderMode(options, layout, disposal);
                // --export-index ของโหมดโฟลเดอร์ = โฟลเดอร์ที่เก็บ index แยกต่อต้นฉบับ
                options = options with { ExportIndexFolder = options.ExportIndexFile, ExportIndexFile = null };
            }
            else
            {
                // a mistyped folder path is neither file nor folder: say so instead of warning that folder options are ignored
                if (!File.Exists(options.InputFile)) throw new FileNotFoundException(Msg.F("Batch_InputMissing", options.InputFile), options.InputFile);
                WarnFolderOnlyOptions(args);
                if (nextToSource) options = options with { SharedFileNames = SplitNameRegistry.ForExistingFiles(options.OutputFolder) };
            }

            if (!LicenseGuard.TryLoadBeforeProcessing()) return ExitCodes.LicenseError;

            try
            {
                // Ctrl+C = หยุดรับงานใหม่ รอไฟล์ที่กำลังเขียนให้เสร็จ แล้วสรุปผล
                using var cancel = new ConsoleCancellation(Msg.Get("Split_CtrlC"));
                return folderMode
                    ? RunFolder(options, new FolderSettings(args.GetNonEmpty(FilePatternOption), args.GetFlag(RecursiveOption), layout, disposal), cancel.Token)
                    : RunFile(options, disposal, cancel.Token);
            }
            catch (InvalidDataException ex)   // index file ไม่ถูกต้อง
            {
                AppLog.Error(ex.Message);
                return ExitCodes.InvalidArguments;
            }
        }

        private static SplitOptions BuildOptions(ParsedArgs args)
        {
            string input = args.GetRequiredFullPath(OptionNames.InputFile);
            return new SplitOptions
            {
                InputFile = input,
                // ไม่ระบุ -o = เขียนข้างต้นฉบับ (โหมดโฟลเดอร์: ข้างต้นฉบับแต่ละไฟล์ ดู SplitOutputLayout.NextToSource)
                OutputFolder = args.GetFullPathOrNull(OptionNames.OutputPath) ?? SourceFolderOf(input),
                BookmarkTarget = args.GetRequired("bookmark-target"),
                IndexFile = args.GetFullPathOrNull(IndexFileOption),
                TextSplit = BuildTextSplit(args),
                ExportIndexFile = args.GetFullPathOrNull("export-index"),
                DryRun = args.GetFlag("dry-run"),
                MaxDegreeOfParallelism = args.GetThreads(SplitOptions.DefaultThreads),
                ChunkSize = args.GetInt("chunk-size", 1000, 1, 1_000_000),
                SmartMode = args.GetFlag("smart-mode"),
                Compress = args.GetFlag("compress"),
                PdfVersion = SplitPdfVersions.Parse(args.GetNonEmpty(PdfVersionOption)),
            };
        }

        /// <summary>
        /// --split-by text: ต้องมี --region และ --match; option ของโหมด text ที่ใส่โดยไม่เลือก text = error (กันเข้าใจผิดว่าใช้แล้ว)
        /// </summary>
        internal static TextSplitSettings? BuildTextSplit(ParsedArgs args)
        {
            string splitBy = (args.GetNonEmpty(SplitByOption) ?? "bookmark").Trim().ToLowerInvariant();
            string? region = args.GetNonEmpty(RegionOption);
            string? match = args.GetNonEmpty(MatchOption);

            if (splitBy == "bookmark")
            {
                if (region != null || match != null || args.GetNonEmpty(StripOption) != null || args.GetNonEmpty(GroupOnOption) != null)
                {
                    throw new ArgumentException(Msg.F("TextSplit_NeedsTextMode", SplitByOption));
                }
                return null;
            }
            if (splitBy != "text")
            {
                throw new ArgumentException(Msg.F("TextSplit_BadSplitBy", splitBy));
            }
            if (region == null || match == null)
            {
                throw new ArgumentException(Msg.F("TextSplit_NeedsRegionAndMatch", RegionOption, MatchOption));
            }
            if (args.GetNonEmpty(IndexFileOption) != null)
            {
                AppLog.Warn(Msg.Get("TextSplit_IndexWins"));
            }

            return new TextSplitSettings(
                TextRegion.Parse(region, RedactionRules.UnitScale(args.Get(UnitsOption))),
                TextSplitSettings.CompilePattern(match),
                args.Get(StripOption) ?? "",
                TextSplitSettings.ParseMode(args.GetNonEmpty(GroupOnOption)));
        }

        /// <summary>--probe: แสดงข้อความ + พิกัด (และค่าที่จับได้ถ้าระบุ --region / --match) ไม่สร้างไฟล์ ไม่ต้องใช้ license</summary>
        private static int RunProbe(ParsedArgs args, string pages)
        {
            string input = args.GetRequiredFullPath(OptionNames.InputFile);
            if (!File.Exists(input))
            {
                throw new ArgumentException(Msg.F("TextSplit_ProbeNeedsFile", input));
            }

            string unit = (args.GetNonEmpty(UnitsOption) ?? "pt").Trim().ToLowerInvariant();
            float scale = RedactionRules.UnitScale(unit);
            string? regionText = args.GetNonEmpty(RegionOption);
            var region = regionText is null ? null : TextRegion.Parse(regionText, scale);
            string? match = args.GetNonEmpty(MatchOption);
            var settings = region is null || match is null
                ? null
                : new TextSplitSettings(region, TextSplitSettings.CompilePattern(match), args.Get(StripOption) ?? "", TextGroupMode.Change);

            var result = SplitTextProbe.Run(input, pages, region, settings);
            SplitTextProbe.Print(result, scale, unit, Console.Out);
            return ExitCodes.Success;
        }

        /// <summary>โฟลเดอร์ที่ต้นฉบับอยู่: input เป็นโฟลเดอร์ = ตัวมันเอง, เป็นไฟล์ = โฟลเดอร์ของไฟล์</summary>
        private static string SourceFolderOf(string input) =>
            Directory.Exists(input) ? input : Path.GetDirectoryName(input) ?? input;

        private static SplitOutputLayout ResolveLayout(bool flat, bool nextToSource)
        {
            if (nextToSource && flat)
            {
                throw new ArgumentException(Msg.F("Split_FlatNeedsOutput", FlatOption, OptionNames.OutputPath));
            }
            if (nextToSource) return SplitOutputLayout.NextToSource;
            return flat ? SplitOutputLayout.Flat : SplitOutputLayout.PerSource;
        }

        /// <summary>
        /// --index-file ระบุหน้าของต้นฉบับ 1 ไฟล์ จึงใช้กับโฟลเดอร์ไม่ได้;
        /// --export-index ในโหมดโฟลเดอร์ต้องเป็นโฟลเดอร์ (index แยกต่อต้นฉบับ) ไม่ใช่ไฟล์ .csv
        /// </summary>
        private static void ValidateFolderMode(SplitOptions options, SplitOutputLayout layout, SourceDisposalSettings disposal)
        {
            if (options.IndexFile != null)
            {
                throw new ArgumentException(Msg.Get("Split_IndexNeedsFile"));
            }
            if (options.ExportIndexFile is { } indexFolder &&
                (File.Exists(indexFolder) || string.Equals(Path.GetExtension(indexFolder), ".csv", StringComparison.OrdinalIgnoreCase)))
            {
                throw new ArgumentException(Msg.F("Split_ExportIndexNeedsFolder", indexFolder));
            }

            // --flat + output = input: ไฟล์ผลลัพธ์ปนกับต้นฉบับ รอบถัดไปจะถูกหยิบมาแยกซ้ำ
            if (layout == SplitOutputLayout.Flat && string.Equals(
                    Path.TrimEndingDirectorySeparator(options.InputFile),
                    Path.TrimEndingDirectorySeparator(options.OutputFolder),
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(Msg.Get("Split_FlatSameFolder"));
            }

            // เขียนข้างต้นฉบับ: ต้นฉบับที่ทำเสร็จต้องออกจากโฟลเดอร์ ไม่งั้นรอบถัดไป (pattern กว้าง) จะปนกับไฟล์ผลลัพธ์
            if (layout == SplitOutputLayout.NextToSource && !disposal.IsActive && !options.DryRun)
            {
                throw new ArgumentException(
                    Msg.F("Split_NoOutputNeedsDisposal", OptionNames.OutputPath, MoveSourceOption, DeleteSourceOption));
            }
        }

        /// <summary>--delete-source / --move-source-to: เลือกได้อย่างเดียว และห้ามย้ายไปโฟลเดอร์เดียวกับต้นฉบับ</summary>
        private static SourceDisposalSettings BuildDisposal(ParsedArgs args, SplitOptions options)
        {
            bool delete = args.GetFlag(DeleteSourceOption);
            string? moveFolder = args.GetFullPathOrNull(MoveSourceOption);
            if (delete && moveFolder != null)
            {
                throw new ArgumentException(Msg.F("Split_DisposalExclusive", DeleteSourceOption, MoveSourceOption));
            }

            string sourceFolder = SourceFolderOf(options.InputFile);
            if (moveFolder != null && SamePath(moveFolder, sourceFolder))
            {
                throw new ArgumentException(Msg.F("Split_MoveSameFolder", MoveSourceOption, sourceFolder));
            }

            var disposal = new SourceDisposalSettings(delete, moveFolder);
            if (disposal.IsActive && options.DryRun)
            {
                AppLog.Info(Msg.F("Split_DryRunDisposal", disposal.Describe()));
            }
            return disposal;
        }

        private static bool SamePath(string a, string b) =>
            string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

        private static void WarnFolderOnlyOptions(ParsedArgs args)
        {
            if (args.GetNonEmpty(FilePatternOption) != null || args.GetFlag(RecursiveOption) || args.GetFlag(FlatOption))
            {
                AppLog.Warn(Msg.F("Split_FolderOnlyOptions", FilePatternOption, RecursiveOption, FlatOption));
            }
        }

        private static int RunFile(SplitOptions options, SourceDisposalSettings disposal, CancellationToken cancellationToken)
        {
            var result = PdfSplitter.Split(options, cancellationToken);

            if (result.Cancelled && result.Plan.Jobs.Count == 0)   // Ctrl+C ระหว่างอ่านข้อความ (--split-by text)
            {
                AppLog.Warn(Msg.Get("TextSplit_Cancelled"));
                return ExitCodes.Cancelled;
            }

            if (options.DryRun)
            {
                AppLog.Info(Msg.F("Split_DryRunPlan", result.Plan.Jobs.Count, result.Plan.TotalPages, result.Plan.Elapsed.TotalSeconds));
                return result.Plan.Jobs.Count > 0 ? ExitCodes.Success : ExitCodes.Error;
            }

            PrintSummary(result);

            if (result.Cancelled) return ExitCodes.Cancelled;
            if (result.Plan.Jobs.Count == 0 || result.Failures.Count > 0) return ExitCodes.Error;

            // แยกครบทุกไฟล์แล้วเท่านั้นจึงลบ/ย้ายต้นฉบับ — ทำไม่สำเร็จ = exit code 1 (ต้นฉบับยังอยู่ รันซ้ำได้)
            return !disposal.IsActive || SourceDisposal.Apply(new SplitSource(options.InputFile, ""), disposal).Succeeded
                ? ExitCodes.Success
                : ExitCodes.Error;
        }

        /// <summary>option ที่ใช้เฉพาะโหมดโฟลเดอร์</summary>
        private sealed record FolderSettings(string? Patterns, bool Recursive, SplitOutputLayout Layout, SourceDisposalSettings Disposal)
        {
            public string PatternText => Patterns ?? SplitInputs.DefaultPattern;
        }

        private static int RunFolder(SplitOptions options, FolderSettings folder, CancellationToken cancellationToken)
        {
            var discovered = SplitInputs.Discover(options.InputFile, folder.Patterns, folder.Recursive, [options.OutputFolder, folder.Disposal.MoveFolder]);
            var sources = folder.Layout == SplitOutputLayout.PerSource ? SplitBatch.ExcludePreviousOutputs(discovered, options.OutputFolder) : discovered;
            if (sources.Count == 0)
            {
                throw new ArgumentException(Msg.F("Split_NoMatchingFiles", folder.PatternText, options.InputFile) +
                                            (folder.Recursive ? "" : Msg.Get("Split_UseRecursiveHint")));
            }

            AppLog.Info(Msg.F(
                "Split_FoundFiles",
                sources.Count,
                options.InputFile,
                folder.PatternText,
                Msg.Get(folder.Recursive ? "Split_SubfoldersYes" : "Split_SubfoldersNo"),
                LayoutText(folder.Layout),
                SplitPdfVersions.Label(options.PdfVersion),
                folder.Disposal.Describe()));

            var batch = SplitBatch.Run(options, sources, folder.Layout, folder.Disposal, cancellationToken);
            PrintBatchSummary(batch, options.DryRun, SplitSkipReport.Write(batch.Files));

            if (batch.Cancelled) return ExitCodes.Cancelled;
            return batch.Files.Count == sources.Count && batch.Files.All(f => f.IsSuccess)
                ? ExitCodes.Success
                : ExitCodes.Error;
        }

        private static void PrintBatchSummary(SplitBatchResult batch, bool dryRun, string? skipReport)
        {
            int ok = batch.Files.Count(f => f.IsSuccess);
            int created = batch.Files.Sum(f => f.Result?.Succeeded ?? 0);
            int planned = batch.Files.Sum(f => f.Result?.Plan.Jobs.Count ?? 0);
            int failedOutputs = batch.Files.Sum(f => f.Result?.Failures.Count ?? 0);

            AppLog.Info(Msg.Get("Split_SumFolderTitle"));
            AppLog.Info(Msg.F("Split_SumSources", batch.Files.Count, ok, batch.Files.Count - ok));
            AppLog.Info(dryRun ? Msg.F("Split_SumToCreate", planned) : Msg.F("Split_SumCreated", created, planned));
            AppLog.Info(Msg.F("Split_SumFailedOutputs", failedOutputs));
            AppLog.Info(Msg.F("Split_SumRenamed", batch.Files.Sum(f => f.Result?.Plan.RenamedFiles ?? 0)));
            PrintDisposalSummary(batch);
            if (batch.Cancelled) AppLog.Warn(Msg.Get("Split_SumBatchCancelled"));
            AppLog.Info(Msg.F("Split_SumElapsed", batch.Elapsed));

            var problems = batch.Files.Where(f => !f.IsSuccess).ToList();
            foreach (var f in problems.Take(MaxFailuresShown))
            {
                AppLog.Error($"[{SplitSkipReport.ReasonOf(f)}] {f.Source.File}: {SplitSkipReport.Describe(f)}");
            }
            if (problems.Count > MaxFailuresShown)
            {
                AppLog.Error(Msg.F("Split_MoreSources", problems.Count - MaxFailuresShown));
            }
            if (skipReport != null)
            {
                AppLog.Info(Msg.F("Split_SkipReportPath", skipReport));
            }
        }

        private static string LayoutText(SplitOutputLayout layout) => layout switch
        {
            SplitOutputLayout.Flat => Msg.Get("Split_LayoutFlat"),
            SplitOutputLayout.NextToSource => Msg.Get("Split_LayoutNextToSource"),
            _ => Msg.Get("Split_LayoutPerSource"),
        };

        private static void PrintDisposalSummary(SplitBatchResult batch)
        {
            var disposed = batch.Files.Where(f => f.SourceDisposal != null).ToList();
            if (disposed.Count == 0) return;

            int failed = disposed.Count(f => !f.SourceDisposal!.Succeeded);
            AppLog.Info(Msg.F("Split_SumDisposal", disposed.Count - failed, failed));
        }

        private static void PrintSummary(SplitResult r)
        {
            double seconds = Math.Max(r.Elapsed.TotalSeconds, 0.001);
            AppLog.Info(Msg.Get("Split_SumTitle"));
            AppLog.Info(Msg.F("Split_SumPages", r.Plan.TotalPages));
            AppLog.Info(r.Plan.Source == SplitPlanSource.Text
                ? Msg.F("Split_SumTextPages", r.Plan.BookmarkCount, r.Plan.SkippedBookmarks)
                : Msg.F("Split_SumBookmarks", r.Plan.BookmarkCount, r.Plan.SkippedBookmarks));
            AppLog.Info(Msg.F("Split_SumJobs", r.Plan.Jobs.Count, r.Plan.RenamedFiles));
            AppLog.Info(Msg.F("Split_SumSucceeded", r.Succeeded));
            AppLog.Info(Msg.F("Split_SumFailed", r.Failures.Count));
            if (r.Cancelled)
            {
                AppLog.Warn(Msg.F("Split_SumCancelled", r.Plan.Jobs.Count - r.Succeeded - r.Failures.Count));
            }
            AppLog.Info(Msg.F("Split_SumElapsedRate", r.Elapsed, r.Succeeded / seconds));

            foreach (var f in r.Failures.Take(MaxFailuresShown))
            {
                AppLog.Error(Msg.F("Split_FailureLine", f.Job.Index, f.Job.FileName, f.Job.StartPage, f.Job.EndPage, f.Error));
            }
            if (r.Failures.Count > MaxFailuresShown)
            {
                AppLog.Error(Msg.F("Split_MoreFiles", r.Failures.Count - MaxFailuresShown));
            }
            if (r.FailureReportFile != null)
            {
                AppLog.Info(Msg.F("Split_FailureReportPath", r.FailureReportFile));
            }
        }
    }
}
