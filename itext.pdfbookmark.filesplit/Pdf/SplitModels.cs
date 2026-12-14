using iText.Kernel.Pdf;

namespace itext.pdfbookmark.filesplit.Pdf
{
    public sealed record SplitOptions
    {
        public required string InputFile { get; init; }
        public required string OutputFolder { get; init; }
        public string BookmarkTarget { get; init; } = "ArchiveFilename";

        /// <summary>ถ้าระบุ จะใช้ index file (filename, start, end) แทนการอ่าน bookmark</summary>
        public string? IndexFile { get; init; }

        /// <summary>ถ้าระบุ (และไม่มี IndexFile) จะแยกตามข้อความในกรอบแทนการอ่าน bookmark</summary>
        public TextSplitSettings? TextSplit { get; init; }

        /// <summary>ถ้าระบุ จะเขียนแผนที่ได้ออกเป็น index file</summary>
        public string? ExportIndexFile { get; init; }

        /// <summary>
        /// โหมดโฟลเดอร์: เขียน index ของแต่ละต้นฉบับเป็น <c>[โฟลเดอร์นี้]\[โฟลเดอร์ย่อย]\[ชื่อต้นฉบับ].csv</c>
        /// (SplitBatch ตั้ง <see cref="ExportIndexFile"/> ต่อไฟล์จากค่านี้)
        /// </summary>
        public string? ExportIndexFolder { get; init; }

        /// <summary>วางแผนอย่างเดียว ไม่สร้างไฟล์ PDF</summary>
        public bool DryRun { get; init; }

        /// <summary>เพดานของจำนวน thread เริ่มต้น — ไฟล์เดียวใช้เกิน 8 thread ไม่เร็วขึ้น (ดู docs/loadtest)</summary>
        public const int MaxDefaultThreads = 8;

        /// <summary>จำนวน thread เริ่มต้นของเครื่องนี้ = จำนวน logical CPU ÷ 2 (ไม่เกิน <see cref="MaxDefaultThreads"/>)</summary>
        public static int DefaultThreads => DefaultThreadsFor(Environment.ProcessorCount);

        /// <summary>
        /// จำนวน thread เริ่มต้นสำหรับเครื่องที่มี logical CPU ตามที่ระบุ: ครึ่งหนึ่ง (≈ จำนวน core จริง) ไม่เกิน 8
        /// จากโหลดเทสต์ 16 thread ช้ากว่า 8 thread ราว 27% และใช้ RAM เกือบเท่าตัว
        /// </summary>
        /// <param name="logicalProcessors">จำนวน logical CPU</param>
        internal static int DefaultThreadsFor(int logicalProcessors) =>
            Math.Clamp(logicalProcessors / 2, 1, MaxDefaultThreads);

        /// <summary>จำนวน thread ที่ทำงานพร้อมกัน (ค่าเริ่มต้น <see cref="DefaultThreads"/>)</summary>
        public int MaxDegreeOfParallelism { get; init; } = DefaultThreads;

        /// <summary>
        /// แต่ละ thread เปิด PdfDocument ต้นฉบับใหม่ทุกกี่ไฟล์ เพื่อคืนหน่วยความจำที่ iText cache ไว้
        /// (ค่ายิ่งมาก เปิดไฟล์น้อยครั้งลง แต่ใช้ RAM มากขึ้น) — ขนาดงานย่อยที่แจกให้ thread คำนวณอัตโนมัติ
        /// </summary>
        public int ChunkSize { get; init; } = 1000;

        /// <summary>Smart mode ของ PdfWriter (ลด object ซ้ำ แต่ช้าลง ส่วนใหญ่ไม่จำเป็นเมื่อคัดลอกจากไฟล์เดียว)</summary>
        public bool SmartMode { get; init; }

        /// <summary>--compress: object streams + Flate level 9 re-encode (lossless, iText core only)</summary>
        public bool Compress { get; init; }

        /// <summary>เวอร์ชัน PDF ของไฟล์ที่แยกออกมา (ค่าเริ่มต้น 1.7)</summary>
        public PdfVersion PdfVersion { get; init; } = PdfVersion.PDF_1_7;

        /// <summary>ข้อความต่อท้ายชื่อรายงานไฟล์ที่ล้มเหลว (โหมดโฟลเดอร์ ใช้แยกรายงานของแต่ละต้นฉบับ)</summary>
        public string? FailureReportTag { get; init; }

        /// <summary>ชื่อไฟล์ที่ใช้ร่วมกันข้ามต้นฉบับ (--flat) — null = ตรวจชื่อซ้ำเฉพาะในต้นฉบับเดียว</summary>
        public SplitNameRegistry? SharedFileNames { get; init; }
    }

    /// <summary>ไฟล์ผลลัพธ์ 1 ไฟล์ = ช่วงหน้าที่ต้องคัดลอก</summary>
    public sealed record SplitJob(int Index, string Title, string FileName, int StartPage, int EndPage);

    /// <summary>แผนมาจากไหน — ใช้เลือกข้อความสรุปผล</summary>
    public enum SplitPlanSource
    {
        Bookmark,
        Index,
        Text,
    }

    /// <summary>
    /// แผนการแยก — โหมด text: BookmarkCount = จำนวนหน้าที่เจอค่า, SkippedBookmarks = หน้าก่อนเจอค่าแรกที่ถูกข้าม
    /// </summary>
    public sealed record SplitPlan(
        int TotalPages,
        int BookmarkCount,
        IReadOnlyList<SplitJob> Jobs,
        int SkippedBookmarks,
        int RenamedFiles,
        TimeSpan Elapsed)
    {
        public SplitPlanSource Source { get; init; } = SplitPlanSource.Bookmark;
    }

    public sealed record SplitFailure(SplitJob Job, string Error);

    public sealed record SplitResult(
        SplitPlan Plan,
        int Succeeded,
        IReadOnlyList<SplitFailure> Failures,
        bool Cancelled,
        TimeSpan Elapsed,
        string? FailureReportFile);

    /// <summary>ตำแหน่งไฟล์ที่แยกออกมาในโหมดโฟลเดอร์</summary>
    public enum SplitOutputLayout
    {
        /// <summary>output\[โฟลเดอร์ย่อย]\ชื่อต้นฉบับ\ (ค่าเริ่มต้น)</summary>
        PerSource,

        /// <summary>--flat: ทุกไฟล์ลง output เดียว</summary>
        Flat,

        /// <summary>ไม่ระบุ --output-path: ลงโฟลเดอร์เดียวกับต้นฉบับแต่ละไฟล์</summary>
        NextToSource,
    }

    /// <summary>ผลของต้นฉบับ 1 ไฟล์ในโหมดโฟลเดอร์ — Result เป็น null เมื่ออ่าน/วางแผนไม่สำเร็จ (Error มีข้อความ)</summary>
    public sealed record SplitFileResult(
        SplitSource Source,
        string OutputFolder,
        SplitResult? Result,
        string? Error,
        SplitSkipReason? ErrorReason = null)
    {
        /// <summary>ผลการลบ/ย้ายต้นฉบับ (null = ไม่ได้ทำ)</summary>
        public SourceDisposalResult? SourceDisposal { get; init; }

        /// <summary>แยกสำเร็จ: มีงานให้ทำ ไม่มีไฟล์ล้มเหลว และไม่ถูกยกเลิกกลางคัน</summary>
        public bool IsSplitSuccess => Error is null && Result is { Cancelled: false, Plan.Jobs.Count: > 0, Failures.Count: 0 };

        /// <summary>สมบูรณ์ทั้งหมด: แยกสำเร็จ และลบ/ย้ายต้นฉบับสำเร็จ (ถ้าสั่งไว้)</summary>
        public bool IsSuccess => IsSplitSuccess && SourceDisposal is null or { Succeeded: true };

        /// <summary>สร้างไฟล์ครบทุกไฟล์จริง (ไม่ใช่ dry-run) — เงื่อนไขก่อนลบ/ย้ายต้นฉบับ</summary>
        public bool AllOutputsWritten => IsSplitSuccess && Result!.Succeeded == Result.Plan.Jobs.Count;
    }

    public sealed record SplitBatchResult(IReadOnlyList<SplitFileResult> Files, bool Cancelled, TimeSpan Elapsed);
}
