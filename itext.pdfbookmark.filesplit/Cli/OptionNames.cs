namespace itext.pdfbookmark.filesplit.Cli
{
    /// <summary>
    /// ชื่อ option ที่หลายคำสั่งใช้ร่วมกัน — นิยาม (CommandCatalog) และการอ่านค่า (คำสั่งต่างๆ) อ้างชื่อเดียวกันจากที่นี่
    /// เปลี่ยนชื่อ option ที่เดียว ไม่ต้องตามแก้สตริงทุกไฟล์ (Sonar S1192)
    /// </summary>
    public static class OptionNames
    {
        public const string InputFile = "input-file";
        public const string InputAlias = "input";
        public const string OutputPath = "output-path";
        public const string OutputAlias = "output";
        public const string Threads = "threads";
        public const string FilePattern = "file-pattern";
        public const string Recursive = "recursive";
    }
}
