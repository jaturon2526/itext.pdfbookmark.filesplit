using System.Diagnostics.CodeAnalysis;
using iText.Kernel.Pdf;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf
{
    /// <summary>
    /// เปิด PdfDocument โดยไม่ทิ้ง file handle ค้างเมื่อเปิดไม่สำเร็จ
    ///
    /// ปัญหาเดิม: <c>new PdfDocument(new PdfReader(a), new PdfWriter(b))</c> — ถ้า constructor ของ PdfDocument
    /// โยน exception (เช่น รหัสผ่านผิด, ไฟล์เสีย) reader/writer ที่สร้างไว้แล้วจะไม่ถูกปิด
    /// บน Windows ไฟล์ผลลัพธ์จึงถูก lock และลบทิ้งไม่ได้
    /// </summary>
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "PdfReader/PdfWriter ถูกส่งให้ PdfDocument เป็นเจ้าของ และถูกปิดใน catch ของ Open/Create เมื่อสร้างเอกสารไม่สำเร็จ")]
    internal static class PdfDocuments
    {
        /// <summary>เปิดแบบอ่านอย่างเดียว</summary>
        /// <param name="input">ไฟล์ PDF</param>
        /// <param name="readerProperties">เช่น รหัสผ่าน (null = ค่าเริ่มต้น)</param>
        /// <returns>เอกสารที่ผู้เรียกต้อง dispose</returns>
        public static PdfDocument OpenRead(string input, ReaderProperties? readerProperties = null)
        {
            var reader = new PdfReader(input, readerProperties ?? new ReaderProperties());
            return Open(reader, null);
        }

        /// <summary>เปิดไฟล์ PDF ที่อยู่ในหน่วยความจำแบบอ่านอย่างเดียว</summary>
        /// <param name="pdf">เนื้อไฟล์ PDF</param>
        /// <returns>เอกสารที่ผู้เรียกต้อง dispose</returns>
        public static PdfDocument OpenRead(byte[] pdf) => Open(new PdfReader(new MemoryStream(pdf, writable: false)), null);

        /// <summary>เปิดต้นฉบับเพื่อเขียนเป็นไฟล์ใหม่ (stamping mode)</summary>
        /// <param name="input">ไฟล์ต้นฉบับ</param>
        /// <param name="output">ไฟล์ผลลัพธ์</param>
        /// <param name="readerProperties">เช่น รหัสผ่านของต้นฉบับ (null = ค่าเริ่มต้น)</param>
        /// <param name="writerProperties">เช่น การเข้ารหัส (null = ค่าเริ่มต้น)</param>
        /// <returns>เอกสารที่ผู้เรียกต้อง dispose</returns>
        public static PdfDocument OpenStamping(
            string input,
            string output,
            ReaderProperties? readerProperties = null,
            WriterProperties? writerProperties = null)
        {
            var reader = new PdfReader(input, readerProperties ?? new ReaderProperties());
            return Open(reader, () => new PdfWriter(output, writerProperties ?? new WriterProperties()));
        }

        /// <summary>สร้างเอกสารใหม่ที่เขียนลง stream ที่ผู้เรียกเป็นเจ้าของ</summary>
        /// <param name="output">stream ปลายทาง</param>
        /// <param name="writerProperties">ค่า writer (null = ค่าเริ่มต้น)</param>
        /// <returns>เอกสารที่ผู้เรียกต้อง dispose</returns>
        public static PdfDocument Create(Stream output, WriterProperties? writerProperties = null)
        {
            var writer = new PdfWriter(output, writerProperties ?? new WriterProperties());
            try
            {
                return new PdfDocument(writer, new DocumentProperties().SetEventCountingMetaInfo(null));
            }
            catch
            {
                CloseQuietly(writer);
                throw;
            }
        }

        /// <summary>ปิดเอกสารโดยไม่ให้ error ตอนปิดบัง error จริง (บันทึกลง log)</summary>
        /// <param name="document">เอกสาร (null = ไม่ทำอะไร)</param>
        public static void CloseQuietly(PdfDocument? document)
        {
            if (document == null || document.IsClosed()) return;
            try
            {
                document.Close();
            }
            catch (Exception ex) when (ex is IOException or iText.Commons.Exceptions.ITextException or InvalidOperationException)
            {
                AppLog.FileOnlyWarn(Msg.F("Pdf_CloseDocFailed", ex.Message));
            }
        }

        private static PdfDocument Open(PdfReader reader, Func<PdfWriter>? createWriter)
        {
            PdfWriter? writer = null;
            try
            {
                writer = createWriter?.Invoke();
                return writer == null ? new PdfDocument(reader) : new PdfDocument(reader, writer);
            }
            catch
            {
                // PdfDocument ยังไม่ได้เป็นเจ้าของ reader/writer → ต้องปิดเองก่อนส่ง exception ต่อ
                CloseQuietly(writer);
                CloseQuietly(reader);
                throw;
            }
        }

        private static void CloseQuietly(PdfWriter? writer)
        {
            if (writer == null) return;
            try
            {
                writer.Close();
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or iText.Commons.Exceptions.ITextException)
            {
                AppLog.FileOnlyWarn(Msg.F("Pdf_CloseWriterFailed", ex.Message));
            }
        }

        private static void CloseQuietly(PdfReader reader)
        {
            try
            {
                reader.Close();
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or iText.Commons.Exceptions.ITextException)
            {
                AppLog.FileOnlyWarn(Msg.F("Pdf_CloseReaderFailed", ex.Message));
            }
        }
    }
}
