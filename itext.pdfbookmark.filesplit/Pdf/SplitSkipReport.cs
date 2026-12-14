using iText.Kernel.Exceptions;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf
{
    /// <summary>สาเหตุที่ต้นฉบับในโหมดโฟลเดอร์ทำไม่สมบูรณ์</summary>
    public enum SplitSkipReason
    {
        /// <summary>ไฟล์เสีย หรือไม่ใช่ PDF</summary>
        Corrupt,

        /// <summary>ไฟล์มีรหัสผ่าน</summary>
        Password,

        /// <summary>ไฟล์ถูก lock / ไม่มีสิทธิ์อ่าน / หายระหว่างทำงาน</summary>
        Access,

        /// <summary>เปิดได้แต่ไม่มี bookmark ที่ใช้แยก</summary>
        NoBookmark,

        /// <summary>เปิดได้ แต่ไฟล์ผลลัพธ์บางไฟล์สร้างไม่สำเร็จ</summary>
        PartialFailure,

        /// <summary>แยกครบแล้ว แต่ลบ/ย้ายต้นฉบับไม่สำเร็จ (ต้นฉบับยังอยู่ที่เดิม)</summary>
        DisposalFailed,
    }

    /// <summary>
    /// สาเหตุของต้นฉบับที่มีปัญหาในโหมดโฟลเดอร์ — เขียนเป็น <c>split-skipped-yyyyMMdd-HHmmss.csv</c> ผ่าน <see cref="BatchProblemReport"/>
    /// </summary>
    public static class SplitSkipReport
    {
        /// <summary>จัดกลุ่ม exception ที่เกิดตอนเปิด/วางแผนต้นฉบับ</summary>
        /// <param name="exception">exception ที่จับได้</param>
        public static SplitSkipReason Classify(Exception exception) => exception switch
        {
            BadPasswordException => SplitSkipReason.Password,
            IOException or UnauthorizedAccessException => SplitSkipReason.Access,   // System.IO (iText แจ้งไฟล์เสียด้วย exception ของตัวเอง)
            _ => SplitSkipReason.Corrupt,
        };

        /// <summary>สาเหตุของต้นฉบับ 1 ไฟล์ (null = สมบูรณ์)</summary>
        /// <param name="file">ผลของต้นฉบับ</param>
        public static SplitSkipReason? ReasonOf(SplitFileResult file)
        {
            if (file.Error != null) return file.ErrorReason ?? SplitSkipReason.Corrupt;
            if (file.Result is null || file.Result.Plan.Jobs.Count == 0) return SplitSkipReason.NoBookmark;
            if (file.Result.Failures.Count > 0) return SplitSkipReason.PartialFailure;
            if (file.SourceDisposal is { Succeeded: false }) return SplitSkipReason.DisposalFailed;
            return null;
        }

        /// <summary>ข้อความอธิบายปัญหา (ใช้ทั้งในรายงานและสรุปบนหน้าจอ)</summary>
        /// <param name="file">ผลของต้นฉบับ</param>
        public static string Describe(SplitFileResult file) => ReasonOf(file) switch
        {
            SplitSkipReason.NoBookmark => Msg.Get("Skip_NoBookmark"),
            SplitSkipReason.PartialFailure =>
                Msg.F("Skip_Partial", file.Result!.Failures.Count, file.Result.Plan.Jobs.Count, file.Result.FailureReportFile ?? "-"),
            SplitSkipReason.DisposalFailed => Msg.F("Skip_DisposalFailed", file.SourceDisposal!.Message),
            null => "",
            _ => file.Error ?? "",
        };

        /// <summary>เขียนรายงานเมื่อมีต้นฉบับที่มีปัญหาอย่างน้อย 1 ไฟล์</summary>
        /// <param name="files">ผลของทุกต้นฉบับ</param>
        /// <param name="folder">โฟลเดอร์ที่เขียน (null = โฟลเดอร์ log หรือ temp)</param>
        /// <returns>path ของรายงาน หรือ null ถ้าไม่มีปัญหา/เขียนไม่ได้</returns>
        public static string? Write(IReadOnlyList<SplitFileResult> files, string? folder = null)
        {
            var problems = files
                .Select(f => (File: f, Reason: ReasonOf(f)))
                .Where(x => x.Reason != null)
                .Select(x => new BatchProblem(x.File.Source.File, x.File.Source.RelativeFolder, x.Reason!.Value.ToString(), Describe(x.File)))
                .ToList();
            return BatchProblemReport.Write("split-skipped", problems, folder);
        }
    }
}
