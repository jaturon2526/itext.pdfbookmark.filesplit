using System.Diagnostics;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf
{
    /// <summary>
    /// แยกหลายต้นฉบับ (โหมดโฟลเดอร์): ทำทีละไฟล์ (แต่ละไฟล์ยังเขียนผลลัพธ์แบบ parallel ภายใน)
    /// ผลลัพธ์ของแต่ละต้นฉบับอยู่ใน <c>output\[โฟลเดอร์ย่อย]\ชื่อไฟล์ต้นฉบับ\</c> ชื่อจึงไม่ชนกันข้ามไฟล์
    /// </summary>
    public static class SplitBatch
    {
        /// <summary>โฟลเดอร์ผลลัพธ์ของต้นฉบับ 1 ไฟล์</summary>
        /// <param name="outputRoot">โฟลเดอร์ output หลัก</param>
        /// <param name="source">ต้นฉบับ</param>
        public static string OutputFolderFor(string outputRoot, SplitSource source) =>
            Path.Combine(outputRoot, source.RelativeFolder, Path.GetFileNameWithoutExtension(source.File));

        /// <summary>index file ของต้นฉบับ 1 ไฟล์ในโหมดโฟลเดอร์: <c>indexRoot\[โฟลเดอร์ย่อย]\[ชื่อต้นฉบับ].csv</c></summary>
        /// <param name="indexRoot">โฟลเดอร์ที่ระบุใน --export-index</param>
        /// <param name="source">ต้นฉบับ</param>
        public static string IndexFileFor(string indexRoot, SplitSource source) =>
            Path.Combine(indexRoot, source.RelativeFolder, Path.GetFileNameWithoutExtension(source.File) + ".csv");

        /// <summary>
        /// ตัดไฟล์ที่อยู่ในโฟลเดอร์ผลลัพธ์ของต้นฉบับอื่น (ผลจากการรันรอบก่อน) — กรณี output = input
        /// เช่น <c>in\a.pdf</c> → <c>in\a\A001.pdf</c> รอบถัดไปต้องไม่หยิบ <c>in\a\A001.pdf</c> มาแยกอีก
        /// </summary>
        /// <param name="sources">ต้นฉบับที่ค้นพบ</param>
        /// <param name="outputRoot">โฟลเดอร์ output หลัก</param>
        public static IReadOnlyList<SplitSource> ExcludePreviousOutputs(IReadOnlyList<SplitSource> sources, string outputRoot)
        {
            var outputFolders = sources
                .Select(s => Path.TrimEndingDirectorySeparator(Path.GetFullPath(OutputFolderFor(outputRoot, s))))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            return sources.Where(s => !IsInsideAny(s.File, outputFolders)).ToList();
        }

        private static bool IsInsideAny(string file, HashSet<string> folders)
        {
            for (string? dir = Path.GetDirectoryName(Path.GetFullPath(file)); !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
            {
                if (folders.Contains(Path.TrimEndingDirectorySeparator(dir))) return true;
            }
            return false;
        }

        /// <summary>แยกทุกต้นฉบับตามลำดับ — ความผิดพลาดของไฟล์หนึ่งไม่หยุดไฟล์อื่น</summary>
        /// <param name="template">ค่าตั้งต้นของทุกไฟล์ (InputFile/OutputFolder ถูกแทนที่ต่อไฟล์)</param>
        /// <param name="sources">ต้นฉบับที่ค้นพบ</param>
        /// <param name="layout">ตำแหน่งผลลัพธ์: แยกโฟลเดอร์ตามต้นฉบับ / รวมโฟลเดอร์เดียว (--flat) / ข้างต้นฉบับ (ไม่ระบุ -o)</param>
        /// <param name="disposal">ลบ/ย้ายต้นฉบับที่แยกสำเร็จครบ (ทำทันทีหลังแต่ละไฟล์)</param>
        /// <param name="cancellationToken">หยุดรับงานใหม่</param>
        public static SplitBatchResult Run(
            SplitOptions template,
            IReadOnlyList<SplitSource> sources,
            SplitOutputLayout layout,
            SourceDisposalSettings disposal,
            CancellationToken cancellationToken)
        {
            if (layout == SplitOutputLayout.Flat) template = template with { SharedFileNames = new SplitNameRegistry() };
            var namesByFolder = new Dictionary<string, SplitNameRegistry>(StringComparer.OrdinalIgnoreCase);

            var total = Stopwatch.StartNew();
            var files = new List<SplitFileResult>(sources.Count);
            bool cancelled = false;

            for (int i = 0; i < sources.Count; i++)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    cancelled = true;
                    break;
                }

                var source = sources[i];
                AppLog.Info($"---------- [{i + 1:N0}/{sources.Count:N0}] {Path.Combine(source.RelativeFolder, Path.GetFileName(source.File))} ----------");

                string outputFolder = OutputFolderFor(layout, template.OutputFolder, source);
                var fileTemplate = layout == SplitOutputLayout.NextToSource
                    ? template with { SharedFileNames = NamesFor(namesByFolder, outputFolder) }
                    : template;
                var fileResult = SplitOne(fileTemplate, source, outputFolder, $"{i + 1:D4}_{Path.GetFileNameWithoutExtension(source.File)}", cancellationToken);
                files.Add(DisposeIfComplete(fileResult, disposal));

                if (fileResult.Result?.Cancelled == true)
                {
                    cancelled = true;
                    break;
                }
            }

            return new SplitBatchResult(files, cancelled, total.Elapsed);
        }

        private static string OutputFolderFor(SplitOutputLayout layout, string outputRoot, SplitSource source) => layout switch
        {
            SplitOutputLayout.Flat => outputRoot,
            SplitOutputLayout.NextToSource => Path.GetDirectoryName(source.File) ?? outputRoot,
            _ => OutputFolderFor(outputRoot, source),
        };

        /// <summary>registry ต่อโฟลเดอร์ (สร้างครั้งแรกจากไฟล์ที่มีอยู่) — ต้นฉบับในโฟลเดอร์เดียวกันใช้ร่วมกัน ชื่อจึงไม่ทับกัน</summary>
        private static SplitNameRegistry NamesFor(Dictionary<string, SplitNameRegistry> namesByFolder, string folder)
        {
            if (!namesByFolder.TryGetValue(folder, out var names))
            {
                names = SplitNameRegistry.ForExistingFiles(folder);
                namesByFolder[folder] = names;
            }
            return names;
        }

        /// <summary>ลบ/ย้ายต้นฉบับเฉพาะเมื่อสร้างไฟล์ครบทุกไฟล์ (ไม่ใช่ dry-run, ไม่ล้มเหลว, ไม่ถูกยกเลิก)</summary>
        private static SplitFileResult DisposeIfComplete(SplitFileResult fileResult, SourceDisposalSettings disposal)
        {
            if (!disposal.IsActive || !fileResult.AllOutputsWritten) return fileResult;
            return fileResult with { SourceDisposal = SourceDisposal.Apply(fileResult.Source, disposal) };
        }

        private static SplitFileResult SplitOne(SplitOptions template, SplitSource source, string outputFolder, string reportTag, CancellationToken cancellationToken)
        {
            var options = template with
            {
                InputFile = source.File,
                OutputFolder = outputFolder,
                FailureReportTag = reportTag,
                ExportIndexFile = template.ExportIndexFolder is { } indexRoot ? IndexFileFor(indexRoot, source) : null,
            };

            try
            {
                var result = PdfSplitter.Split(options, cancellationToken);
                AppLog.Info(Msg.F("Batch_FileResult", result.Succeeded, result.Plan.Jobs.Count, result.Failures.Count, outputFolder));
                return new SplitFileResult(source, outputFolder, result, null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // fault barrier: ต้นฉบับที่เสีย/เปิดไม่ได้ (iText โยน exception หลายชนิด) ต้องไม่ทำให้ต้นฉบับอื่นหยุด
                var reason = SplitSkipReport.Classify(ex);
                AppLog.Error(Msg.F("Batch_SourceFailed", source.File, reason, ex.Message), ex);
                return new SplitFileResult(source, outputFolder, null, ex.Message, reason);
            }
        }
    }
}
