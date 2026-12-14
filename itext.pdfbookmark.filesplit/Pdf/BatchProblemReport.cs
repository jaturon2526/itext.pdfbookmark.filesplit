using System.Text;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf
{
    /// <summary>ไฟล์ต้นฉบับ 1 ไฟล์ที่ทำไม่สำเร็จ สำหรับรายงาน CSV</summary>
    /// <param name="File">path ของต้นฉบับ</param>
    /// <param name="RelativeFolder">โฟลเดอร์ย่อยเทียบกับ input ("" = ระดับบนสุด)</param>
    /// <param name="Reason">สาเหตุแบบสั้น (ชื่อ enum ไม่มี , หรือ ") เช่น Corrupt, Password, Access</param>
    /// <param name="Error">ข้อความอธิบาย</param>
    public sealed record BatchProblem(string File, string RelativeFolder, string Reason, string Error);

    /// <summary>
    /// รายงานต้นฉบับที่มีปัญหา (<c>&lt;prefix&gt;-yyyyMMdd-HHmmss.csv</c> ในโฟลเดอร์ log) — ใช้ร่วมกันทุกคำสั่งแบบ batch
    /// แยกจาก log ปกติ เพื่อให้คนที่ต้องตามไฟล์ต่อเห็นแค่รายชื่อ + สาเหตุ (log ปกติยังมี stack trace ครบ)
    /// </summary>
    public static class BatchProblemReport
    {
        private const string Header = "File,RelativeFolder,Reason,Error";

        /// <summary>เขียนรายงานเมื่อมีปัญหาอย่างน้อย 1 รายการ</summary>
        /// <param name="prefix">ต้นชื่อไฟล์ เช่น "split-skipped"</param>
        /// <param name="problems">รายการปัญหา</param>
        /// <param name="folder">โฟลเดอร์ที่เขียน (null = โฟลเดอร์ log หรือ temp)</param>
        /// <returns>path ของรายงาน หรือ null ถ้าไม่มีปัญหา/เขียนไม่ได้</returns>
        public static string? Write(string prefix, IReadOnlyCollection<BatchProblem> problems, string? folder = null)
        {
            if (problems.Count == 0) return null;

            try
            {
                string target = folder ?? AppLog.LogDirectory ?? Path.GetTempPath();
                Directory.CreateDirectory(target);
                string path = Path.Combine(target, $"{prefix}-{DateTime.Now:yyyyMMdd-HHmmss}.csv");

                var sb = new StringBuilder(Header).AppendLine();
                foreach (var p in problems)
                {
                    sb.Append(SplitIndexFile.Quote(p.File)).Append(',')
                      .Append(SplitIndexFile.Quote(p.RelativeFolder)).Append(',')
                      .Append(p.Reason).Append(',')   // ชื่อ enum ไม่มี , หรือ " จึงไม่ต้อง quote
                      .Append(SplitIndexFile.Quote(p.Error)).AppendLine();
                }

                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));   // BOM ให้ Excel อ่านภาษาไทยได้
                return path;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Error(Msg.F("Skip_ReportFailed", ex.Message), ex);
                return null;
            }
        }
    }
}
