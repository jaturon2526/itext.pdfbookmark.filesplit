using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using itext.pdfbookmark.filesplit.IO;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf.Templating
{
    public sealed class TemplateBatchOptions
    {
        public required string Template { get; init; }
        public required string Data { get; init; }
        public string? Detail { get; init; }
        public string? Key { get; init; }
        public bool DataSorted { get; init; }
        public required string OutputFolder { get; init; }
        public string? FontDirectory { get; init; }
        public bool UseSystemFonts { get; init; }
        public int MaxDegreeOfParallelism { get; init; } = Environment.ProcessorCount;

        /// <summary>ทำแค่ N เอกสารแรก (ทดสอบ template) — null = ทั้งหมด</summary>
        public int? Limit { get; init; }

        /// <summary>เก็บ HTML ที่ render แล้วไว้ใน output\_html (ไว้ตรวจ template)</summary>
        public bool SaveHtml { get; init; }

        /// <summary>อ่านข้อมูลและตั้งชื่อไฟล์อย่างเดียว ไม่สร้าง PDF</summary>
        public bool DryRun { get; init; }
    }

    public sealed record TemplateFailure(int Index, string FileName, string Key, string Error);

    public sealed record TemplateBatchResult(
        int Total,
        int Succeeded,
        IReadOnlyList<TemplateFailure> Failures,
        bool Cancelled,
        TimeSpan Elapsed,
        string? FailureReportFile);

    /// <summary>
    /// สร้างเอกสารจำนวนมากจาก template + data
    /// producer (thread เดียว): อ่านข้อมูลแบบ stream + ตั้งชื่อไฟล์ไม่ให้ซ้ำ → คิวแบบจำกัดขนาด
    /// consumer (หลาย thread): render + แปลง + รวม PDF
    /// คิวจำกัดขนาดทำให้ RAM คงที่ แม้ข้อมูลมีหลายแสนเอกสาร
    /// </summary>
    public static class TemplateBatchRunner
    {
        private static readonly TimeSpan ProgressInterval = TimeSpan.FromSeconds(5);

        /// <summary>สถานะที่ producer / consumer ใช้ร่วมกันระหว่างรัน 1 ครั้ง</summary>
        private sealed class BatchState
        {
            public required TemplateBatchOptions Options { get; init; }
            public required CompiledTemplates Templates { get; init; }
            public required string? Key { get; init; }
            public required string? HtmlFolder { get; init; }
            public required CancellationTokenSource Linked { get; init; }
            public required BlockingCollection<DocumentJob> Queue { get; init; }
            public ConcurrentQueue<TemplateFailure> Failures { get; } = new();
            public int Produced;
            public int Succeeded;
            public Exception? Fatal;
        }

        public static TemplateBatchResult Run(TemplateBatchOptions options, CancellationToken cancellationToken = default)
        {
            var stopwatch = Stopwatch.StartNew();

            var manifest = TemplateManifest.Load(options.Template);
            var templates = CompiledTemplates.Compile(manifest);
            string? key = string.IsNullOrWhiteSpace(options.Key) ? manifest.Data.Key : options.Key;

            AppLog.Info($"template: {manifest.Name ?? manifest.Folder} ({manifest.Sections.Count} sections: {string.Join(", ", manifest.Sections.Select(s => s.Name))})");
            string detail = options.Detail != null ? $" + {options.Detail}" : "";
            AppLog.Info($"data: {options.Data}{detail}");

            var records = RecordSourceFactory.Open(options.Data, options.Detail, key, options.DataSorted, manifest.Data.ColumnTypes);

            int threads = Math.Clamp(options.MaxDegreeOfParallelism, 1, PdfBatch.MaxThreads);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            using var queue = new BlockingCollection<DocumentJob>(boundedCapacity: threads * 4);
            var state = new BatchState
            {
                Options = options,
                Templates = templates,
                Key = key,
                HtmlFolder = PrepareOutputFolders(options),
                Linked = linked,
                Queue = queue,
            };

            Task[] workers = options.DryRun
                ? []
                : Enumerable.Range(0, threads)
                    .Select(_ => Task.Factory.StartNew(() => Consume(state), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default))
                    .ToArray();

            var writeTimer = Stopwatch.StartNew();
            bool cancelled;
            using (new Timer(_ => Report(state, writeTimer.Elapsed), null, ProgressInterval, ProgressInterval))
            {
                cancelled = Produce(state, records, workers);
            }

            if (state.Fatal != null)
            {
                throw new InvalidOperationException(Msg.F("Template_RendererFailed", state.Fatal.Message), state.Fatal);
            }

            cancelled |= cancellationToken.IsCancellationRequested;
            Report(state, writeTimer.Elapsed);

            var failureList = state.Failures.OrderBy(f => f.Index).ToList();
            string? report = failureList.Count > 0 ? WriteFailureReport(failureList) : null;
            return new TemplateBatchResult(state.Produced, state.Succeeded, failureList, cancelled, stopwatch.Elapsed, report);
        }

        /// <summary>สร้างโฟลเดอร์ผลลัพธ์ (+ _html เมื่อ --save-html) คืน path ของ _html หรือ null</summary>
        private static string? PrepareOutputFolders(TemplateBatchOptions options)
        {
            Directory.CreateDirectory(options.OutputFolder);
            if (!options.SaveHtml) return null;

            string htmlFolder = Path.Combine(options.OutputFolder, "_html");
            Directory.CreateDirectory(htmlFolder);
            return htmlFolder;
        }

        /// <summary>
        /// producer (thread เดียว): อ่านข้อมูล + ตั้งชื่อไฟล์ไม่ให้ซ้ำ → ใส่คิว แล้วรอ consumer ทำงานที่เหลือให้เสร็จ
        /// </summary>
        /// <returns><c>true</c> ถ้าถูกยกเลิกกลางคัน</returns>
        private static bool Produce(BatchState state, IEnumerable<DataRecord> records, Task[] workers)
        {
            var options = state.Options;
            var token = state.Linked.Token;
            try
            {
                var names = new SplitFileNames(1024);
                foreach (var record in records)
                {
                    if (token.IsCancellationRequested || (options.Limit is { } limit && state.Produced >= limit)) break;

                    int index = state.Produced + 1;
                    string rendered = state.Templates.Render(state.Templates.FileName, record, new Dictionary<string, object?> { ["_index"] = index });
                    string fileName = names.Next(rendered, index);

                    if (!options.DryRun)
                    {
                        state.Queue.Add(new DocumentJob(index, fileName, record), token);
                    }
                    Interlocked.Increment(ref state.Produced);
                }

                if (names.RenamedCount > 0)
                {
                    AppLog.Warn(Msg.F("Template_Renamed", names.RenamedCount));
                }
                return false;
            }
            catch (OperationCanceledException)
            {
                return true;
            }
            finally
            {
                state.Queue.CompleteAdding();
                Task.WaitAll(workers, CancellationToken.None);   // รองานที่อยู่ในคิวให้เสร็จเสมอ แม้ถูกยกเลิก
            }
        }

        /// <summary>consumer (หลาย thread): render + แปลง + รวม PDF — 1 renderer ต่อ thread</summary>
        private static void Consume(BatchState state)
        {
            DocumentRenderer renderer;
            try
            {
                renderer = new DocumentRenderer(state.Templates, state.Options.FontDirectory, state.Options.UseSystemFonts, state.HtmlFolder);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // เช่น ฟอนต์เลขหน้าเสีย — ทุก thread จะล้มเหมือนกัน จึงหยุดทั้ง batch แล้วรายงานครั้งเดียว
                Interlocked.CompareExchange(ref state.Fatal, ex, null);
                state.Linked.Cancel();
                return;
            }

            foreach (var job in state.Queue.GetConsumingEnumerable())
            {
                if (state.Linked.Token.IsCancellationRequested) break;
                RenderOne(state, renderer, job);
            }
        }

        private static void RenderOne(BatchState state, DocumentRenderer renderer, DocumentJob job)
        {
            string path = Path.Combine(state.Options.OutputFolder, job.FileName);
            try
            {
                renderer.Render(job, path);
                Interlocked.Increment(ref state.Succeeded);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // fault barrier: เอกสารที่ล้มเหลวถูกบันทึกลงรายงาน แล้วทำเอกสารถัดไปต่อ
                string k = state.Key != null && job.Record.TryGetValue(state.Key, out var kv) ? ValueConverter.KeyString(kv) : "";
                state.Failures.Enqueue(new TemplateFailure(job.Index, job.FileName, k, ex.Message));
                AppLog.FileOnlyError(Msg.F("Template_DocFailed", job.FileName, job.Index), ex);
                FileUtil.TryDelete(path);
            }
        }

        private static void Report(BatchState state, TimeSpan elapsed)
        {
            int produced = Volatile.Read(ref state.Produced);
            if (state.Options.DryRun)
            {
                AppLog.Info(Msg.F("Template_DryRun", produced));
                return;
            }

            int succeeded = Volatile.Read(ref state.Succeeded);
            int failed = state.Failures.Count;
            int done = succeeded + failed;
            double rate = elapsed.TotalSeconds > 0 ? done / elapsed.TotalSeconds : 0;
            AppLog.Info(Msg.F("Template_Progress", produced, done, succeeded, failed, rate));
        }

        private static string? WriteFailureReport(IReadOnlyList<TemplateFailure> failures)
        {
            try
            {
                string folder = AppLog.LogDirectory ?? Path.GetTempPath();
                string path = Path.Combine(folder, $"html2pdf-failed-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
                var sb = new StringBuilder("Index,Key,FileName,Error").AppendLine();
                foreach (var f in failures)
                {
                    sb.Append(f.Index).Append(',')
                      .Append(SplitIndexFile.Quote(f.Key)).Append(',')
                      .Append(SplitIndexFile.Quote(f.FileName)).Append(',')
                      .Append(SplitIndexFile.Quote(f.Error)).AppendLine();
                }
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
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
