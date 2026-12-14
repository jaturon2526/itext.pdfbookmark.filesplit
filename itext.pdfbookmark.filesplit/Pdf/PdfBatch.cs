using System.Collections.Concurrent;
using itext.pdfbookmark.filesplit.IO;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf
{
    /// <summary>คู่ไฟล์ต้นฉบับ → ไฟล์ผลลัพธ์ 1 งาน</summary>
    public readonly record struct FileJob(string Input, string Output);

    /// <summary>
    /// โครงงานแบบ batch ที่ทุกคำสั่งใช้ร่วมกัน: แปลง input (ไฟล์เดียว / โฟลเดอร์) เป็นรายการงาน
    /// แล้วประมวลผลแบบ parallel โดยงานที่ล้มเหลวไม่ทำให้งานอื่นหยุด
    /// </summary>
    internal static class PdfBatch
    {
        public const int MaxThreads = 256;

        /// <summary>
        /// สร้างรายการงานจาก --input-file / --output-path
        /// </summary>
        /// <param name="input">ไฟล์ PDF หรือโฟลเดอร์</param>
        /// <param name="output">ไฟล์/โฟลเดอร์ปลายทาง (null = ข้างไฟล์ต้นฉบับ)</param>
        /// <param name="suffix">ส่วนท้ายชื่อไฟล์เมื่อไม่ระบุ output เช่น "_encrypted"</param>
        /// <param name="writesOutput">false = โหมดอ่านอย่างเดียว (ไม่บังคับ output และไม่ตรวจว่าเขียนทับต้นฉบับ)</param>
        /// <returns>รายการงานเรียงตามชื่อไฟล์</returns>
        public static List<FileJob> BuildJobs(string input, string? output, string suffix, bool writesOutput = true)
        {
            if (File.Exists(input))
            {
                var job = new FileJob(input, SingleOutput(input, output, suffix));
                if (writesOutput) FileUtil.EnsureDifferent(job.Input, job.Output);
                return [job];
            }

            if (!Directory.Exists(input))
            {
                throw new FileNotFoundException(Msg.F("Batch_InputMissing", input), input);
            }

            var jobs = FolderJobs(input, output, writesOutput);
            if (writesOutput)
            {
                foreach (var job in jobs) FileUtil.EnsureDifferent(job.Input, job.Output);
            }
            return jobs;
        }

        /// <summary>input ไฟล์เดียว: ไม่ระบุ = ข้างต้นฉบับ + suffix, โฟลเดอร์ = ชื่อเดิมในโฟลเดอร์นั้น, อื่นๆ = ชื่อไฟล์ที่ระบุ</summary>
        private static string SingleOutput(string input, string? output, string suffix)
        {
            if (string.IsNullOrEmpty(output))
            {
                return Path.Combine(Path.GetDirectoryName(input)!, Path.GetFileNameWithoutExtension(input) + suffix + ".pdf");
            }
            return FileUtil.LooksLikeFolder(output) ? Path.Combine(output, Path.GetFileName(input)) : output;
        }

        /// <summary>input เป็นโฟลเดอร์: ทุกไฟล์ .pdf → ชื่อเดิมในโฟลเดอร์ปลายทาง</summary>
        private static List<FileJob> FolderJobs(string input, string? output, bool writesOutput)
        {
            string outputFolder = output ?? "";
            if (writesOutput && (string.IsNullOrWhiteSpace(outputFolder) || File.Exists(outputFolder)))
            {
                throw new ArgumentException(Msg.Get("Batch_FolderNeedsOutput"));
            }

            var jobs = Directory.EnumerateFiles(input, "*.pdf")
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .Select(f => new FileJob(f, Path.Combine(outputFolder, Path.GetFileName(f))))
                .ToList();
            return jobs.Count > 0 ? jobs : throw new ArgumentException(Msg.F("Batch_NoPdf", input));
        }

        /// <summary>
        /// ประมวลผลทุกงานแบบ parallel — exception ของงานหนึ่งถูกบันทึกเป็นความล้มเหลวของไฟล์นั้น
        /// (fault barrier: ต้องดักทุกชนิดเพราะ iText โยน exception ได้หลายแบบ และงานที่เหลือต้องทำต่อ)
        /// </summary>
        /// <typeparam name="TJob">ชนิดของงาน</typeparam>
        /// <param name="jobs">รายการงาน</param>
        /// <param name="maxDegreeOfParallelism">จำนวน thread (บังคับให้อยู่ใน 1–256)</param>
        /// <param name="operation">ชื่องานสำหรับ log เช่น "watermark"</param>
        /// <param name="fileOf">ชื่อไฟล์ของงาน (ใช้ในรายงานความล้มเหลว)</param>
        /// <param name="process">งานจริงของแต่ละไฟล์</param>
        /// <param name="cleanup">เรียกเมื่องานล้มเหลว เช่น ลบไฟล์ผลลัพธ์ที่ไม่สมบูรณ์</param>
        /// <param name="cancellationToken">ยกเลิกงานที่ยังไม่เริ่ม</param>
        /// <returns>รายการ (ไฟล์, ข้อความ error) ของงานที่ล้มเหลว</returns>
        public static List<(string File, string Error)> RunParallel<TJob>(
            IEnumerable<TJob> jobs,
            int maxDegreeOfParallelism,
            string operation,
            Func<TJob, string> fileOf,
            Action<TJob> process,
            Action<TJob>? cleanup,
            CancellationToken cancellationToken)
        {
            var failures = new ConcurrentQueue<(string, string)>();
            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Clamp(maxDegreeOfParallelism, 1, MaxThreads),
                CancellationToken = cancellationToken,
            };

            Parallel.ForEach(jobs, parallelOptions, job =>
            {
                try
                {
                    process(job);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    failures.Enqueue((fileOf(job), ex.Message));
                    AppLog.FileOnlyError(Msg.F("Batch_JobFailed", operation, fileOf(job)), ex);
                    cleanup?.Invoke(job);
                }
            });

            return failures.ToList();
        }

        /// <summary>RunParallel สำหรับงานไฟล์ → ไฟล์: ลบไฟล์ผลลัพธ์ที่ไม่สมบูรณ์เมื่อล้มเหลว</summary>
        /// <param name="jobs">รายการงาน</param>
        /// <param name="maxDegreeOfParallelism">จำนวน thread</param>
        /// <param name="operation">ชื่องานสำหรับ log</param>
        /// <param name="process">งานจริงของแต่ละไฟล์</param>
        /// <param name="cancellationToken">ยกเลิกงานที่ยังไม่เริ่ม</param>
        /// <returns>รายการงานที่ล้มเหลว</returns>
        public static List<(string File, string Error)> RunFileJobs(
            IEnumerable<FileJob> jobs,
            int maxDegreeOfParallelism,
            string operation,
            Action<FileJob> process,
            CancellationToken cancellationToken) =>
            RunParallel(jobs, maxDegreeOfParallelism, operation, j => j.Input, process, j => FileUtil.TryDelete(j.Output), cancellationToken);
    }
}
