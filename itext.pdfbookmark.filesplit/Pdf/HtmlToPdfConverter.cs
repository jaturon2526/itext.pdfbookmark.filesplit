using System.Diagnostics;
using iText.Html2pdf;
using iText.Html2pdf.Attach.Impl;
using iText.Html2pdf.Resolver.Font;
using itext.pdfbookmark.filesplit.IO;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf
{
    public sealed class HtmlToPdfOptions
    {
        /// <summary>ไฟล์ .html หรือโฟลเดอร์ที่มีไฟล์ .html / .htm</summary>
        public required string Input { get; init; }

        /// <summary>ไฟล์ .pdf (กรณี input เป็นไฟล์) หรือโฟลเดอร์ปลายทาง</summary>
        public string? Output { get; init; }

        /// <summary>โฟลเดอร์ฟอนต์เพิ่มเติม (เช่น ฟอนต์ไทย) ถ้าไม่ระบุ อักษรไทยอาจไม่แสดง</summary>
        public string? FontDirectory { get; init; }

        /// <summary>ลงทะเบียนฟอนต์ของ Windows ด้วย (สะดวก แต่เริ่มงานช้าลง)</summary>
        public bool UseSystemFonts { get; init; }

        /// <summary>ตำแหน่งอ้างอิงของรูป/CSS แบบ relative (ค่าเริ่มต้น = โฟลเดอร์ของไฟล์ html)</summary>
        public string? BaseUri { get; init; }

        /// <summary>สร้าง bookmark จาก h1–h6</summary>
        public bool Bookmarks { get; init; }

        public int MaxDegreeOfParallelism { get; init; } = Environment.ProcessorCount;
    }

    public sealed record HtmlToPdfResult(int Total, int Succeeded, IReadOnlyList<(string File, string Error)> Failures, TimeSpan Elapsed);

    /// <summary>
    /// แปลง HTML → PDF ด้วย iText pdfHTML
    /// ภาษาไทย: ต้องมีฟอนต์ไทย (--font-dir) และ pdfCalligraph + license เพื่อจัดตำแหน่งสระ/วรรณยุกต์
    /// </summary>
    public static class HtmlToPdfConverter
    {
        private static readonly string[] HtmlExtensions = [".html", ".htm"];

        public static HtmlToPdfResult Convert(HtmlToPdfOptions options, CancellationToken cancellationToken = default)
        {
            var stopwatch = Stopwatch.StartNew();
            var jobs = BuildJobs(options);
            AppLog.Info(Msg.F("Html2Pdf_Start", jobs.Count));

            int succeeded = 0;

            // FontProvider ไม่ thread-safe และการอ่านโฟลเดอร์ฟอนต์ใช้เวลา → สร้าง 1 ชุดต่อ thread แล้วใช้ซ้ำ
            using var properties = new ThreadLocal<ConverterProperties>(() => CreateProperties(options));

            var failures = PdfBatch.RunParallel(
                jobs,
                options.MaxDegreeOfParallelism,
                "html2pdf",
                job => job.Input,
                job =>
                {
                    ConvertOne(job.Input, job.Output, properties.Value!, options.BaseUri);
                    Interlocked.Increment(ref succeeded);
                    AppLog.FileOnlyInfo($"html2pdf: {job.Input} → {job.Output}");
                },
                job => FileUtil.TryDelete(job.Output),
                cancellationToken);

            return new HtmlToPdfResult(jobs.Count, succeeded, failures, stopwatch.Elapsed);
        }

        private static void ConvertOne(string htmlFile, string pdfFile, ConverterProperties properties, string? baseUri)
        {
            // base URI ต่อไฟล์: รูป/CSS แบบ relative อ้างจากโฟลเดอร์ของ html นั้น
            properties.SetBaseUri(baseUri ?? (Path.GetDirectoryName(htmlFile) + Path.DirectorySeparatorChar));

            FileUtil.EnsureParentFolder(pdfFile);

            using var input = new FileStream(htmlFile, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024);
            using var output = new FileStream(pdfFile, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024);
            HtmlConverter.ConvertToPdf(input, output, properties);
        }

        private static ConverterProperties CreateProperties(HtmlToPdfOptions options)
        {
            // (standard PDF fonts, ฟอนต์ที่มากับ pdfHTML, system fonts)
            var fontProvider = new DefaultFontProvider(true, true, options.UseSystemFonts);

            if (!string.IsNullOrWhiteSpace(options.FontDirectory))
            {
                int count = fontProvider.AddDirectory(options.FontDirectory);
                AppLog.FileOnlyInfo(Msg.F("Html2Pdf_FontsLoaded", options.FontDirectory, count));
            }

            var properties = new ConverterProperties().SetFontProvider(fontProvider);
            if (options.Bookmarks)
            {
                properties.SetOutlineHandler(OutlineHandler.CreateStandardHandler());
            }
            return properties;
        }

        /// <summary>ไม่ระบุ = ชื่อเดียวกับ html, โฟลเดอร์ = ชื่อเดิมในโฟลเดอร์นั้น, อื่นๆ = ไฟล์ที่ระบุ</summary>
        private static string SingleOutput(string input, string? output)
        {
            if (string.IsNullOrEmpty(output)) return Path.ChangeExtension(input, ".pdf");
            return FileUtil.LooksLikeFolder(output)
                ? Path.Combine(output, Path.GetFileNameWithoutExtension(input) + ".pdf")
                : output;
        }

        private static List<FileJob> BuildJobs(HtmlToPdfOptions options)
        {
            string input = options.Input;

            if (File.Exists(input))
            {
                return [new FileJob(input, SingleOutput(input, options.Output))];
            }

            if (Directory.Exists(input))
            {
                string outputFolder = string.IsNullOrWhiteSpace(options.Output) ? input : options.Output;
                if (File.Exists(outputFolder))
                {
                    throw new ArgumentException(Msg.Get("Common_FolderNeedsFolderOutput"));
                }

                var files = Directory.EnumerateFiles(input)
                    .Where(f => HtmlExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .Select(f => new FileJob(f, Path.Combine(outputFolder, Path.GetFileNameWithoutExtension(f) + ".pdf")))
                    .ToList();

                if (files.Count == 0) throw new ArgumentException(Msg.F("Html2Pdf_NoHtml", input));
                return files;
            }

            throw new FileNotFoundException(Msg.F("Batch_InputMissing", input), input);
        }
    }
}
