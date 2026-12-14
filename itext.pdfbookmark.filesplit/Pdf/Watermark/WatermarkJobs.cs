using itext.pdfbookmark.filesplit.IO;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf.Watermark
{
    /// <summary>ต้นฉบับ 1 ไฟล์ → ไฟล์ผลลัพธ์ พร้อมโฟลเดอร์ย่อย (relative) สำหรับรายงาน</summary>
    public sealed record WatermarkJob(string Input, string Output, string RelativeFolder);

    /// <summary>
    /// สร้างรายการงานของ watermark:
    /// input ไฟล์เดียว = กติกาเดิมของ <see cref="PdfBatch.BuildJobs"/>,
    /// input โฟลเดอร์ = กรองด้วย --file-pattern / --recursive (ตัวค้นหาเดียวกับ split) และสร้างโฟลเดอร์ย่อยตามต้นฉบับใต้ --output-path
    /// </summary>
    internal static class WatermarkJobs
    {
        public const string Suffix = "_watermark";

        public static List<WatermarkJob> Build(WatermarkOptions options)
        {
            if (File.Exists(options.Input))
            {
                return PdfBatch.BuildJobs(options.Input, options.Output, Suffix)
                    .Select(j => new WatermarkJob(j.Input, j.Output, ""))
                    .ToList();
            }

            if (!Directory.Exists(options.Input))
            {
                throw new FileNotFoundException(Msg.F("Batch_InputMissing", options.Input), options.Input);
            }

            string? outputFolder = options.Output;
            if (string.IsNullOrWhiteSpace(outputFolder) || File.Exists(outputFolder))
            {
                throw new ArgumentException(Msg.Get("Batch_FolderNeedsOutput"));
            }

            // output อยู่ใต้ input: ไม่หยิบไฟล์ที่ใส่ลายน้ำแล้ว (รอบก่อน) มาทำซ้ำ
            var sources = SplitInputs.Discover(options.Input, options.FilePattern, options.Recursive, [outputFolder]);
            if (sources.Count == 0)
            {
                throw new ArgumentException(Msg.F("Batch_NoPdf", options.Input));
            }

            var jobs = sources
                .Select(s => new WatermarkJob(s.File, Path.Combine(outputFolder, s.RelativeFolder, Path.GetFileName(s.File)), s.RelativeFolder))
                .ToList();
            foreach (var job in jobs) FileUtil.EnsureDifferent(job.Input, job.Output);
            return jobs;
        }
    }
}
