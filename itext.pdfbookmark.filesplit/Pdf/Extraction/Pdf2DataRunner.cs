using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using iText.Pdf2Data;
using iText.Pdf2Data.Result;
// pdf2Data 3.x: template เป็นคลาส Template ใน namespace iText.Pdf2Data.Template
using Pdf2DataTemplate = iText.Pdf2Data.Template.Template;
using itext.pdfbookmark.filesplit.IO;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf.Extraction
{
    public enum Pdf2DataFormat { Json, Xml, Both }

    public sealed class Pdf2DataOptions
    {
        /// <summary>ไฟล์ template (PDF) ที่สร้างจาก pdf2Data Editor 3.x</summary>
        public required string Template { get; init; }

        /// <summary>ไฟล์ PDF หรือโฟลเดอร์ที่มีไฟล์ PDF</summary>
        public required string Input { get; init; }

        /// <summary>ไฟล์ผลลัพธ์ หรือโฟลเดอร์ (ค่าเริ่มต้น = ข้างไฟล์ต้นฉบับ)</summary>
        public string? Output { get; init; }

        public Pdf2DataFormat Format { get; init; } = Pdf2DataFormat.Json;

        /// <summary>ไฟล์ CSV สรุปผลทุกไฟล์ (จำนวน field ที่ถูกต้อง / เตือน / error)</summary>
        public string? SummaryFile { get; init; }

        public int MaxDegreeOfParallelism { get; init; } = Environment.ProcessorCount;
    }

    /// <summary>Field statistics from pdf2Data (every format: JSON is built from the same ParsingResult)</summary>
    public sealed record Pdf2DataFileResult(string Input, IReadOnlyList<string> Outputs, int Correct, int Warnings, int Errors);

    public sealed record Pdf2DataResult(
        IReadOnlyList<Pdf2DataFileResult> Files,
        IReadOnlyList<(string File, string Error)> Failures,
        TimeSpan Elapsed);

    /// <summary>
    /// ดึงข้อมูลจาก PDF ตาม template ของ iText pdf2Data 3.x (itext7.pdf2data 3.0.0) แล้วบันทึกเป็น JSON / XML
    /// Pdf2DataExtractor ไม่ได้ระบุว่า thread-safe → สร้าง template + extractor 1 ชุดต่อ thread
    ///
    /// อ่าน PDF ครั้งเดียวต่อไฟล์ (Recognize): XML จาก ParsingResult.SaveToXML, JSON สร้างเองจาก ParsingResult
    /// (Pdf2DataJson — pdf2Data 3.0 ไม่มี RecognizeToJson ซึ่งเพิ่งมีใน 3.1)
    /// </summary>
    public static class Pdf2DataRunner
    {
        public static Pdf2DataResult Run(Pdf2DataOptions options, CancellationToken cancellationToken = default)
        {
            var stopwatch = Stopwatch.StartNew();

            if (!File.Exists(options.Template))
            {
                throw new FileNotFoundException(Msg.F("Pdf2Data_TemplateMissing", options.Template), options.Template);
            }
            if (!options.Template.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                AppLog.Warn(Msg.Get("Pdf2Data_TemplateIsPdf"));
            }

            var jobs = BuildJobs(options);
            AppLog.Info(Msg.F("Pdf2Data_Start", jobs.Count, Path.GetFileName(options.Template), options.Format.ToString().ToLowerInvariant()));

            // ตรวจ template ก่อนเริ่ม (error เรื่อง template/license จะได้เห็นครั้งเดียว ไม่ใช่ทุกไฟล์)
            _ = Worker.Create(options.Template);
            using var workers = new ThreadLocal<Worker>(() => Worker.Create(options.Template));

            string templateName = Path.GetFileName(options.Template);
            var results = new ConcurrentQueue<Pdf2DataFileResult>();
            var failures = PdfBatch.RunParallel(
                jobs,
                options.MaxDegreeOfParallelism,
                "pdf2data",
                job => job.Input,
                job => results.Enqueue(ProcessFile(workers.Value!, job.Input, job.OutputBase, options.Format, templateName)),
                cleanup: null,
                cancellationToken);

            var files = results.OrderBy(r => r.Input, StringComparer.OrdinalIgnoreCase).ToList();
            if (!string.IsNullOrWhiteSpace(options.SummaryFile))
            {
                WriteSummary(options.SummaryFile, files, failures);
            }
            return new Pdf2DataResult(files, failures, stopwatch.Elapsed);
        }

        private sealed class Worker
        {
            private Worker(Pdf2DataTemplate template)
            {
                Extractor = new Pdf2DataExtractor(template);
            }

            public Pdf2DataExtractor Extractor { get; }

            public static Worker Create(string templatePdf) => new(Pdf2DataExtractor.ParseTemplateFromPDF(templatePdf));
        }

        private static Pdf2DataFileResult ProcessFile(Worker worker, string input, string outputBase, Pdf2DataFormat format, string templateName)
        {
            FileUtil.EnsureParentFolder(outputBase);

            ParsingResult result = worker.Extractor.Recognize(input);
            int correct = result.GetCorrectNumber();
            int warnings = result.GetWarningsNumber();
            int errors = result.GetErrorsNumber();
            var outputs = new List<string>();

            if (format is Pdf2DataFormat.Xml or Pdf2DataFormat.Both)
            {
                string path = outputBase + ".xml";
                result.SaveToXML(path);
                outputs.Add(path);
            }

            if (format is Pdf2DataFormat.Json or Pdf2DataFormat.Both)
            {
                string path = outputBase + ".json";
                var document = new Pdf2DataDocument(Path.GetFileName(input), templateName, correct, warnings, errors, Pdf2DataResults.Fields(result));
                Pdf2DataJson.Write(path, document);
                outputs.Add(path);
            }

            AppLog.FileOnlyInfo(Msg.F("Pdf2Data_File", input, correct, warnings, errors));
            return new Pdf2DataFileResult(input, outputs, correct, warnings, errors);
        }

        /// <summary>สถานะในไฟล์สรุป: error / warning / ok</summary>
        private static string SummaryStatus(Pdf2DataFileResult f)
        {
            if (f.Errors > 0) return "error";
            return f.Warnings > 0 ? "warning" : "ok";
        }

        /// <summary>outputBase = path ไม่รวมนามสกุล (.json / .xml เติมตอนบันทึก)</summary>
        private static List<(string Input, string OutputBase)> BuildJobs(Pdf2DataOptions options)
        {
            static string StripExt(string path) =>
                path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
                    ? Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileNameWithoutExtension(path))
                    : path;

            if (File.Exists(options.Input))
            {
                string name = Path.GetFileNameWithoutExtension(options.Input);
                string outputBase = options.Output switch
                {
                    null or "" => Path.Combine(Path.GetDirectoryName(options.Input)!, name),
                    var o when FileUtil.LooksLikeFolder(o) => Path.Combine(o, name),
                    var o => StripExt(o),
                };
                return [(options.Input, outputBase)];
            }

            if (Directory.Exists(options.Input))
            {
                string outputFolder = string.IsNullOrWhiteSpace(options.Output) ? options.Input : options.Output;
                if (File.Exists(outputFolder)) throw new ArgumentException(Msg.Get("Common_FolderNeedsFolderOutput"));

                var jobs = Directory.EnumerateFiles(options.Input, "*.pdf")
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .Select(f => (f, Path.Combine(outputFolder, Path.GetFileNameWithoutExtension(f))))
                    .ToList();
                if (jobs.Count == 0) throw new ArgumentException(Msg.F("Batch_NoPdf", options.Input));
                return jobs;
            }

            throw new FileNotFoundException(Msg.F("Batch_InputMissing", options.Input), options.Input);
        }

        private static void WriteSummary(string path, IReadOnlyList<Pdf2DataFileResult> files, IReadOnlyList<(string File, string Error)> failures)
        {
            FileUtil.EnsureParentFolder(path);

            var sb = new StringBuilder("File,Status,Correct,Warnings,Errors,Output,Message").AppendLine();
            foreach (var f in files)
            {
                string status = SummaryStatus(f);
                sb.Append(SplitIndexFile.Quote(f.Input)).Append(',').Append(status).Append(',')
                  .Append(f.Correct).Append(',').Append(f.Warnings).Append(',').Append(f.Errors).Append(',')
                  .Append(SplitIndexFile.Quote(string.Join(" | ", f.Outputs))).Append(",\"\"").AppendLine();
            }
            foreach (var (file, error) in failures)
            {
                sb.Append(SplitIndexFile.Quote(file)).Append(",failed,0,0,0,\"\",").Append(SplitIndexFile.Quote(error)).AppendLine();
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            AppLog.Info(Msg.F("Pdf2Data_Summary", path));
        }
    }
}
