namespace itext.pdfbookmark.filesplit.Pdf
{
    /// <summary>
    /// ชื่อไฟล์ที่ใช้แล้วร่วมกันข้ามต้นฉบับ (โหมดโฟลเดอร์ + --flat ที่ทุกไฟล์ลงโฟลเดอร์เดียว)
    /// ชื่อที่ซ้ำกับต้นฉบับก่อนหน้าจะถูกเติม _2, _3 ... ตามลำดับต้นฉบับ (ผลเหมือนเดิมทุกครั้งที่รันซ้ำ)
    /// ใช้ทีละต้นฉบับ (SplitBatch ทำต้นฉบับตามลำดับ) จึงไม่ต้อง lock
    /// </summary>
    public sealed class SplitNameRegistry
    {
        private readonly HashSet<string> _used = new(StringComparer.OrdinalIgnoreCase);   // NTFS ไม่แยกตัวพิมพ์

        /// <summary>
        /// registry ที่จองชื่อไฟล์ทุกไฟล์ที่มีอยู่แล้วในโฟลเดอร์ (โหมดเขียนข้างต้นฉบับ)
        /// → ไฟล์ที่แยกออกมาไม่เขียนทับต้นฉบับหรือไฟล์อื่นในโฟลเดอร์นั้น
        /// </summary>
        /// <param name="folder">โฟลเดอร์ปลายทาง</param>
        public static SplitNameRegistry ForExistingFiles(string folder)
        {
            var registry = new SplitNameRegistry();
            if (Directory.Exists(folder))
            {
                foreach (string file in Directory.EnumerateFiles(folder)) registry._used.Add(Path.GetFileName(file));
            }
            return registry;
        }

        /// <summary>จำนวนไฟล์ที่ถูกเปลี่ยนชื่อเพราะซ้ำกับต้นฉบับอื่น</summary>
        public int RenamedCount { get; private set; }

        /// <summary>จองชื่อ — คืนชื่อเดิมถ้ายังว่าง ไม่งั้นคืนชื่อที่เติม _n</summary>
        /// <param name="fileName">ชื่อไฟล์ เช่น A001.pdf</param>
        public string Reserve(string fileName)
        {
            if (_used.Add(fileName)) return fileName;

            string stem = Path.GetFileNameWithoutExtension(fileName);
            string extension = Path.GetExtension(fileName);
            int n = 2;
            string candidate = $"{stem}_{n}{extension}";
            while (!_used.Add(candidate))
            {
                n++;
                candidate = $"{stem}_{n}{extension}";
            }
            RenamedCount++;
            return candidate;
        }

        /// <summary>จองชื่อของทุกงานในแผน แล้วคืนแผนที่ใช้ชื่อใหม่ (RenamedFiles รวมจำนวนที่เปลี่ยนเพิ่ม)</summary>
        /// <param name="plan">แผนของต้นฉบับ 1 ไฟล์</param>
        public SplitPlan Apply(SplitPlan plan)
        {
            int before = RenamedCount;
            var jobs = plan.Jobs.Select(j => j with { FileName = Reserve(j.FileName) }).ToList();
            return plan with { Jobs = jobs, RenamedFiles = plan.RenamedFiles + (RenamedCount - before) };
        }
    }
}
