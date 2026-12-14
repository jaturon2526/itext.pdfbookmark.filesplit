using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.IO
{
    /// <summary>งานไฟล์ที่ใช้ร่วมกันทุกคำสั่ง (รวมไว้จุดเดียวแทนการเขียนซ้ำในแต่ละคลาส)</summary>
    internal static class FileUtil
    {
        /// <summary>สร้างโฟลเดอร์ของไฟล์ปลายทางถ้ายังไม่มี</summary>
        /// <param name="filePath">path ของไฟล์ที่จะเขียน</param>
        public static void EnsureParentFolder(string filePath)
        {
            string? folder = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }
        }

        /// <summary>
        /// ลบไฟล์ผลลัพธ์ที่สร้างไม่สำเร็จ — ถ้าลบไม่ได้ (เช่น ถูก lock) จะบันทึกลง log แล้วทำงานต่อ
        /// </summary>
        /// <param name="path">ไฟล์ที่ต้องการลบ</param>
        /// <returns><c>true</c> ถ้าไม่มีไฟล์เหลืออยู่แล้ว</returns>
        public static bool TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.FileOnlyWarn(Msg.F("File_DeleteFailed", path, ex.Message));
                return false;
            }
        }

        /// <summary>เขียนไฟล์ชั่วคราว (ชื่อไม่ซ้ำ) ก่อนแล้วค่อยแทนที่ ป้องกันไฟล์เสียถ้าโปรแกรมหยุดกลางคัน</summary>
        /// <param name="path">ไฟล์ปลายทาง</param>
        /// <param name="data">ข้อมูลที่จะเขียน</param>
        public static void WriteAllBytesAtomic(string path, byte[] data)
        {
            string temp = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllBytes(temp, data);
                File.Move(temp, path, overwrite: true);
            }
            finally
            {
                TryDelete(temp);
            }
        }

        /// <summary>เขียนข้อความแบบ atomic (ใช้กับไฟล์ config / cache)</summary>
        /// <param name="path">ไฟล์ปลายทาง</param>
        /// <param name="text">ข้อความ UTF-8</param>
        public static void WriteAllTextAtomic(string path, string text) =>
            WriteAllBytesAtomic(path, System.Text.Encoding.UTF8.GetBytes(text));

        /// <summary>path ของไฟล์ปลายทางชี้ไปที่ไฟล์ต้นฉบับหรือไม่ (NTFS ไม่แยกตัวพิมพ์)</summary>
        /// <param name="input">ไฟล์ต้นฉบับ</param>
        /// <param name="output">ไฟล์ปลายทาง</param>
        /// <exception cref="ArgumentException">เมื่อเป็นไฟล์เดียวกัน</exception>
        public static void EnsureDifferent(string input, string output)
        {
            if (string.Equals(Path.GetFullPath(input), Path.GetFullPath(output), StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(Msg.F("File_OutputIsInput", input));
            }
        }

        /// <summary>ข้อความที่ผู้ใช้ใส่ลงท้ายด้วย \ หรือ / (ตั้งใจให้เป็นโฟลเดอร์)</summary>
        /// <param name="path">path ที่ผู้ใช้ระบุ</param>
        public static bool LooksLikeFolder(string path) =>
            Directory.Exists(path) || path.EndsWith('\\') || path.EndsWith('/');
    }
}
