using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using iText.Kernel.Pdf;
using itext.pdfbookmark.filesplit.IO;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf
{
    /// <summary>
    /// แยก PDF ไฟล์ใหญ่ 1 ไฟล์ออกเป็นไฟล์ย่อยจำนวนมากแบบ parallel
    ///
    /// 1. วางแผน (SplitPlanner) ครั้งเดียว: ได้รายการ (ชื่อไฟล์, หน้าเริ่ม, หน้าจบ) ที่ไม่ซ้ำกัน
    /// 2. แบ่งรายการเป็นงานย่อยเล็ก ๆ (เรียงตามหน้า, อย่างน้อย 4 ก้อนต่อ thread) แล้วกระจายให้หลาย thread
    ///    ให้ทุก thread มีงานทำจนจบ
    /// 3. แต่ละ thread เปิด PdfDocument ต้นฉบับของตัวเองครั้งเดียว ใช้ต่อข้ามงานย่อย (PdfDocument ไม่ thread-safe
    ///    จึงแชร์ข้าม thread ไม่ได้ และการเปิดใหม่ = cache เย็น ใช้ CPU มาก) แล้วเปิดใหม่ทุก ChunkSize ไฟล์
    ///    เพื่อคืนหน่วยความจำที่ iText cache object ที่อ่านแล้วไว้
    /// </summary>
    public static class PdfSplitter
    {
        private const int OutputBufferSize = 64 * 1024;
        private static readonly TimeSpan ProgressInterval = TimeSpan.FromSeconds(5);

        private sealed class Counters
        {
            public int Succeeded;
            public int Failed;
        }

        public static SplitResult Split(SplitOptions options, CancellationToken cancellationToken = default)
        {
            if (!File.Exists(options.InputFile))
            {
                throw new FileNotFoundException(Msg.F("Splitter_InputMissing", options.InputFile), options.InputFile);
            }

            var total = Stopwatch.StartNew();
            AppLog.Info(Msg.F("Splitter_Reading", options.InputFile));

            SplitPlan plan;
            if (!string.IsNullOrWhiteSpace(options.IndexFile))
            {
                AppLog.Info(Msg.F("Splitter_UsingIndex", options.IndexFile));
                plan = SplitPlanner.CreatePlanFromIndex(options.InputFile, options.IndexFile) with { Source = SplitPlanSource.Index };
            }
            else if (options.TextSplit is { } textSplit)
            {
                try
                {
                    plan = SplitTextPlanner.CreatePlan(options.InputFile, textSplit, options.MaxDegreeOfParallelism, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    var empty = new SplitPlan(0, 0, [], 0, 0, total.Elapsed) { Source = SplitPlanSource.Text };
                    return new SplitResult(empty, 0, [], true, total.Elapsed, null);
                }
            }
            else
            {
                plan = SplitPlanner.CreatePlan(options.InputFile, options.BookmarkTarget);
            }
            WarnIfSourceNewer(options);
            if (options.SharedFileNames is { } sharedNames)
            {
                int before = plan.RenamedFiles;
                plan = sharedNames.Apply(plan);
                if (plan.RenamedFiles > before)
                {
                    AppLog.Warn(Msg.F("Splitter_SharedRenamed", plan.RenamedFiles - before));
                }
            }
            AppLog.Info(Msg.F("Splitter_Planned", plan.TotalPages, plan.Jobs.Count, plan.Elapsed.TotalSeconds));

            if (!string.IsNullOrWhiteSpace(options.ExportIndexFile) && plan.Jobs.Count > 0)
            {
                SplitIndexFile.Write(options.ExportIndexFile, plan.Jobs);
                AppLog.Info(Msg.F("Splitter_IndexWritten", options.ExportIndexFile));
            }

            if (plan.Jobs.Count == 0 || options.DryRun)
            {
                if (options.DryRun) AppLog.Info(Msg.Get("Splitter_DryRun"));
                return new SplitResult(plan, 0, [], false, total.Elapsed, null);
            }

            Directory.CreateDirectory(options.OutputFolder);

            int threads = Math.Clamp(options.MaxDegreeOfParallelism, 1, 256);
            int reopenAfter = Math.Max(1, options.ChunkSize);
            int unitSize = WorkUnitSize(plan.Jobs.Count, threads, reopenAfter);
            var chunks = plan.Jobs.Chunk(unitSize).ToList();

            AppLog.Info(Msg.F("Splitter_Start", options.OutputFolder, threads, chunks.Count, unitSize));

            var counters = new Counters();
            var failures = new ConcurrentQueue<SplitFailure>();
            bool cancelled = false;
            var writeTimer = Stopwatch.StartNew();

            using (new Timer(_ => ReportProgress(counters, plan.Jobs.Count, writeTimer.Elapsed), null, ProgressInterval, ProgressInterval))
            {
                try
                {
                    Parallel.ForEach(
                        Partitioner.Create(chunks, EnumerablePartitionerOptions.NoBuffering),   // แจกงานทีละก้อน ใครว่างก็หยิบต่อ
                        new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = cancellationToken },
                        () => new SourceHandle(options.InputFile, reopenAfter),                  // 1 ต้นฉบับต่อ thread
                        (chunk, _, source) =>
                        {
                            ProcessChunk(options, chunk, source, counters, failures, cancellationToken);
                            return source;
                        },
                        source => source.Dispose());
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                }
            }

            cancelled |= cancellationToken.IsCancellationRequested;
            ReportProgress(counters, plan.Jobs.Count, writeTimer.Elapsed);

            var failureList = failures.OrderBy(f => f.Job.Index).ToList();
            string? report = failureList.Count > 0 ? WriteFailureReport(failureList, options.FailureReportTag) : null;

            return new SplitResult(plan, counters.Succeeded, failureList, cancelled, total.Elapsed, report);
        }

        private const int UnitsPerThread = 4;

        /// <summary>
        /// ขนาดงานย่อย: ให้มีอย่างน้อย UnitsPerThread ก้อนต่อ thread (เดิมใช้ก้อนละ 1000 ไฟล์ ทำให้ 8,206 ไฟล์ได้แค่ 9 ก้อน
        /// → 16 thread ทำงานจริงแค่ 9 และรอก้อนสุดท้ายนาน) ไม่เกิน reopenAfter
        /// งานย่อยเล็กไม่ทำให้ช้า เพราะต้นฉบับเปิดครั้งเดียวต่อ thread (<see cref="SourceHandle"/>)
        /// </summary>
        internal static int WorkUnitSize(int jobCount, int threads, int reopenAfter)
        {
            int perUnit = (int)Math.Ceiling(jobCount / ((double)Math.Max(1, threads) * UnitsPerThread));
            return Math.Clamp(perUnit, 1, Math.Max(1, reopenAfter));
        }

        /// <summary>ต้นฉบับของ 1 thread: เปิดเมื่อใช้ครั้งแรก ใช้ต่อข้ามงานย่อย และเปิดใหม่ทุก reopenAfter ไฟล์</summary>
        internal sealed class SourceHandle(string inputFile, int reopenAfter) : IDisposable
        {
            private PdfDocument? _document;
            private int _usedFiles;

            /// <summary>จำนวนครั้งที่เปิดต้นฉบับ (ใช้ในเทสต์)</summary>
            public int OpenCount { get; private set; }

            public PdfDocument Get()
            {
                if (_document != null && _usedFiles >= reopenAfter) Reset();
                if (_document == null)
                {
                    _document = PdfDocuments.OpenRead(inputFile);
                    OpenCount++;
                }
                _usedFiles++;
                return _document;
            }

            /// <summary>ปิดต้นฉบับ (เช่น หลัง error สถานะภายในอาจเสีย) — ครั้งถัดไปจะเปิดใหม่</summary>
            public void Reset()
            {
                PdfDocuments.CloseQuietly(_document);
                _document = null;
                _usedFiles = 0;
            }

            public void Dispose() => Reset();
        }

        private static void ProcessChunk(
            SplitOptions options,
            SplitJob[] jobs,
            SourceHandle source,
            Counters counters,
            ConcurrentQueue<SplitFailure> failures,
            CancellationToken cancellationToken)
        {
            foreach (var job in jobs)
            {
                if (cancellationToken.IsCancellationRequested) return;

                string outputPath = Path.Combine(options.OutputFolder, job.FileName);
                try
                {
                    WriteJob(source.Get(), job, outputPath, options);
                    Interlocked.Increment(ref counters.Succeeded);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // fault barrier: ไฟล์ที่ล้มเหลวถูกบันทึกลงรายงาน แล้วทำไฟล์ถัดไปต่อ
                    Interlocked.Increment(ref counters.Failed);
                    failures.Enqueue(new SplitFailure(job, ex.Message));
                    AppLog.FileOnlyError(Msg.F("Splitter_JobFailed", job.FileName, job.StartPage, job.EndPage), ex);
                    FileUtil.TryDelete(outputPath);

                    // สถานะภายในของ source อาจเสียหลัง error → เปิดใหม่สำหรับไฟล์ถัดไป
                    source.Reset();
                }
            }
        }

        private static void WarnIfSourceNewer(SplitOptions options)
        {
            var sourceVersion = SplitPdfVersions.ReadHeaderVersion(options.InputFile);
            if (!SplitPdfVersions.IsSourceNewer(sourceVersion, options.PdfVersion)) return;

            AppLog.Warn(Msg.F("Splitter_SourceNewer", sourceVersion!.ToString(2), SplitPdfVersions.Label(options.PdfVersion)));
        }

        private static string ReportSuffix(string? tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return "";

            var invalid = Path.GetInvalidFileNameChars();
            string safe = new(tag.Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c).ToArray());
            return "-" + (safe.Length > 80 ? safe[..80] : safe);
        }

        private static void WriteJob(PdfDocument source, SplitJob job, string outputPath, SplitOptions options)
        {
            var writerProperties = new WriterProperties().SetPdfVersion(options.PdfVersion);

            // FileMode.Create = เขียนทับไฟล์เดิม (ไม่ต้อง Exists/Delete แยก ลดการเรียก file system)
            if (options.SmartMode) writerProperties.UseSmartMode();
            if (options.Compress) SplitCompression.Apply(writerProperties, options.PdfVersion);
            using var stream = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None, OutputBufferSize);

            var target = PdfDocuments.Create(stream, writerProperties);
            try
            {
                source.CopyPagesTo(job.StartPage, job.EndPage, target);
                if (options.Compress) SplitCompression.RecompressStreams(target);
            }
            catch
            {
                // ปิดแบบเงียบ: เอกสารที่ยังไม่มีหน้าจะ throw ตอน Close และบัง error จริง
                PdfDocuments.CloseQuietly(target);
                throw;
            }
            target.Close();
        }

        private static void ReportProgress(Counters counters, int total, TimeSpan elapsed)
        {
            int ok = Volatile.Read(ref counters.Succeeded);
            int failed = Volatile.Read(ref counters.Failed);
            int done = ok + failed;
            double rate = elapsed.TotalSeconds > 0 ? done / elapsed.TotalSeconds : 0;
            string eta = rate > 0 ? TimeSpan.FromSeconds((total - done) / rate).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture) : "--:--:--";

            AppLog.Info(Msg.F("Splitter_Progress", done, total, 100.0 * done / total, ok, failed, rate, eta));
        }

        private static string? WriteFailureReport(IReadOnlyList<SplitFailure> failures, string? tag)
        {
            try
            {
                string folder = AppLog.LogDirectory ?? Path.GetTempPath();
                string path = Path.Combine(folder, $"split-failed-{DateTime.Now:yyyyMMdd-HHmmss}{ReportSuffix(tag)}.csv");

                // มี column FileName/StartPage/EndPage จึงใช้ไฟล์นี้เป็น --index-file เพื่อรันเฉพาะไฟล์ที่ล้มเหลวซ้ำได้
                var sb = new StringBuilder("Index,Title,FileName,StartPage,EndPage,Error").AppendLine();
                foreach (var f in failures)
                {
                    sb.Append(f.Job.Index).Append(',')
                      .Append(SplitIndexFile.Quote(f.Job.Title)).Append(',')
                      .Append(SplitIndexFile.Quote(f.Job.FileName)).Append(',')
                      .Append(f.Job.StartPage).Append(',')
                      .Append(f.Job.EndPage).Append(',')
                      .Append(SplitIndexFile.Quote(f.Error)).AppendLine();
                }

                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));   // BOM ให้ Excel อ่านภาษาไทยได้
                return path;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Error(Msg.F("Splitter_ReportFailed", ex.Message), ex);
                return null;
            }
        }
    }
}
