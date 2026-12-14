using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using iText.IO.Font;
using iText.Kernel.Colors;
using iText.Kernel.Font;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Extgstate;
using iText.Kernel.Pdf.Xobject;
using iText.Layout.Element;
using iText.Layout.Properties;
using itext.pdfbookmark.filesplit.IO;
using itext.pdfbookmark.filesplit.Logging;
using LayoutCanvas = iText.Layout.Canvas;
using Rectangle = iText.Kernel.Geom.Rectangle;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf.Watermark
{
    public sealed class WatermarkOptions
    {
        public required string Input { get; init; }
        public string? Output { get; init; }

        /// <summary>ข้อความ (ขึ้นบรรทัดใหม่ด้วย \n) รองรับ {page} {pages} {date} {file}</summary>
        public required string Text { get; init; }

        /// <summary>ไฟล์ฟอนต์ (.ttf/.otf หรือ .ttc,index) ที่หาไว้แล้ว — null = Helvetica (ภาษาอังกฤษเท่านั้น)</summary>
        public string? FontFile { get; init; }

        public float FontSize { get; init; } = 60;
        public Color Color { get; init; } = new DeviceRgb(0x99, 0x99, 0x99);
        public float Opacity { get; init; } = 0.3f;

        /// <summary>องศา ทวนเข็มนาฬิกา</summary>
        public float Rotation { get; init; } = 45;

        /// <summary>center, top-left, top-center, top-right, middle-left, middle-right, bottom-left, bottom-center, bottom-right, tile</summary>
        public string Position { get; init; } = "center";

        /// <summary>ระยะจากขอบ (pt) สำหรับตำแหน่งที่ไม่ใช่ center/tile</summary>
        public float Margin { get; init; } = 36;

        /// <summary>ระยะห่างระหว่างข้อความเมื่อ position = tile (pt)</summary>
        public float TileGap { get; init; } = 80;

        /// <summary>true = วางใต้เนื้อหา (ข้อความ/รูปของเอกสารทับลายน้ำ), false = วางทับเนื้อหา</summary>
        public bool Behind { get; init; }

        public ISet<int>? Pages { get; init; }

        /// <summary>input เป็นโฟลเดอร์: wildcard ชื่อไฟล์ คั่นด้วย ; (null = *.pdf)</summary>
        public string? FilePattern { get; init; }

        /// <summary>input เป็นโฟลเดอร์: ค้นโฟลเดอร์ย่อยด้วย (output สร้างโฟลเดอร์ย่อยตามต้นฉบับ)</summary>
        public bool Recursive { get; init; }

        /// <summary>true = เขียนทับไฟล์ผลลัพธ์ที่มีอยู่, false = ข้าม (รันซ้ำแล้วทำต่อจากที่ค้าง)</summary>
        public bool Overwrite { get; init; }

        public int MaxDegreeOfParallelism { get; init; } = Environment.ProcessorCount;
    }

    /// <param name="Succeeded">จำนวนไฟล์ที่ใส่ลายน้ำสำเร็จ</param>
    /// <param name="PagesStamped">จำนวนหน้าที่ใส่ลายน้ำ</param>
    /// <param name="SkippedExisting">ไฟล์ที่ข้ามเพราะมีผลลัพธ์อยู่แล้ว (ไม่ได้ใส่ --overwrite)</param>
    /// <param name="NotStarted">ไฟล์ที่ยังไม่ได้เริ่มเพราะกด Ctrl+C</param>
    /// <param name="Failures">ไฟล์ที่ล้มเหลว เรียงตาม path</param>
    /// <param name="ReportFile">รายงาน CSV ของไฟล์ที่ล้มเหลว (null = ไม่มี)</param>
    /// <param name="Elapsed">เวลาที่ใช้</param>
    public sealed record WatermarkResult(
        int Succeeded,
        int PagesStamped,
        int SkippedExisting,
        int NotStarted,
        IReadOnlyList<BatchProblem> Failures,
        string? ReportFile,
        TimeSpan Elapsed)
    {
        public bool Cancelled => NotStarted > 0;
    }

    /// <summary>
    /// ใส่ลายน้ำข้อความด้วย iText layout (Canvas + Paragraph) วาดครั้งเดียวเป็น Form XObject แล้ววางซ้ำทุกจุด/ทุกหน้า
    /// ภาษาไทย: ใช้ฟอนต์ที่มีอักษรไทย + pdfCalligraph (มีใน project) + license เพื่อวางสระ/วรรณยุกต์ถูกตำแหน่ง
    /// </summary>
    public static class PdfWatermarker
    {
        /// <summary>ต่อท้ายชื่อไฟล์ระหว่างเขียน — ไม่ใช่ .pdf จึงไม่ถูกหยิบเป็นต้นฉบับ และไม่ถูกนับว่า "มีผลลัพธ์แล้ว"</summary>
        public const string PartialSuffix = ".partial";

        private const string ReportPrefix = "watermark-failed";

        public static WatermarkResult Run(WatermarkOptions options, CancellationToken cancellationToken = default)
        {
            var stopwatch = Stopwatch.StartNew();
            var jobs = WatermarkJobs.Build(options);

            // อ่านไฟล์ฟอนต์ครั้งเดียว แล้วสร้าง PdfFont ใหม่ต่อเอกสาร (PdfFont ใช้ข้ามเอกสาร/thread ไม่ได้)
            var fontBytes = LoadFont(options.FontFile, out int ttcIndex);
            CheckGlyphs(options, fontBytes, ttcIndex);

            List<WatermarkJob> existing = options.Overwrite ? [] : jobs.Where(j => File.Exists(j.Output)).ToList();
            foreach (var job in existing) AppLog.FileOnlyInfo(Msg.F("Watermarker_OutputExists", job.Output));
            var pending = existing.Count == 0 ? jobs : jobs.Except(existing).ToList();

            AppLog.Info(Msg.F("Watermarker_Start", pending.Count, options.FontFile ?? "Helvetica"));

            var failures = new ConcurrentQueue<BatchProblem>();
            int succeeded = 0, pages = 0, notStarted = 0;
            var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(options.MaxDegreeOfParallelism, 1, PdfBatch.MaxThreads) };

            Parallel.ForEach(pending, parallelOptions, job =>
            {
                // Ctrl+C: ไม่เริ่มไฟล์ใหม่ ส่วนไฟล์ที่กำลังทำอยู่ทำต่อจนเสร็จ
                if (cancellationToken.IsCancellationRequested)
                {
                    Interlocked.Increment(ref notStarted);
                    return;
                }

                try
                {
                    int stamped = StampToOutput(job, options, fontBytes, ttcIndex);
                    Interlocked.Increment(ref succeeded);
                    Interlocked.Add(ref pages, stamped);
                    AppLog.FileOnlyInfo(Msg.F("Watermarker_File", job.Input, job.Output, stamped));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)   // fault barrier: iText โยนได้หลายชนิด ไฟล์อื่นต้องทำต่อ
                {
                    failures.Enqueue(new BatchProblem(job.Input, job.RelativeFolder, SplitSkipReport.Classify(ex).ToString(), ex.Message));
                    AppLog.FileOnlyError(Msg.F("Batch_JobFailed", "watermark", job.Input), ex);
                }
            });

            var failureList = failures.OrderBy(f => f.File, StringComparer.OrdinalIgnoreCase).ToList();
            string? report = BatchProblemReport.Write(ReportPrefix, failureList);
            return new WatermarkResult(succeeded, pages, existing.Count, notStarted, failureList, report, stopwatch.Elapsed);
        }

        /// <summary>
        /// เขียนลงไฟล์ชั่วคราวข้างปลายทางก่อน แล้วค่อยเปลี่ยนชื่อ — ถ้าโปรแกรมถูกปิดกลางคัน
        /// จะเหลือแค่ไฟล์ .partial (ไม่ใช่ไฟล์ .pdf ครึ่งๆ ที่รอบถัดไปเข้าใจว่าเสร็จแล้วและข้ามไป)
        /// </summary>
        private static int StampToOutput(WatermarkJob job, WatermarkOptions options, byte[]? fontBytes, int ttcIndex)
        {
            string temp = job.Output + PartialSuffix;
            try
            {
                int stamped = StampFile(job.Input, temp, options, fontBytes, ttcIndex);
                File.Move(temp, job.Output, overwrite: options.Overwrite);
                return stamped;
            }
            finally
            {
                FileUtil.TryDelete(temp);   // สำเร็จ = ไม่มีไฟล์แล้ว (no-op), ล้มเหลว = ลบไฟล์ครึ่งๆ
            }
        }

        private static int StampFile(string input, string output, WatermarkOptions options, byte[]? fontBytes, int ttcIndex)
        {
            FileUtil.EnsureParentFolder(output);
            using var document = PdfDocuments.OpenStamping(input, output);
            PdfFont font = CreateFont(fontBytes, ttcIndex);
            var state = new PdfExtGState().SetFillOpacity(options.Opacity).SetStrokeOpacity(options.Opacity);
            var stamps = new StampCache(document, font, options);

            int total = document.GetNumberOfPages();
            string date = DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
            string file = Path.GetFileNameWithoutExtension(input);
            int stamped = 0;

            for (int p = 1; p <= total; p++)
            {
                if (!PageRange.Contains(options.Pages, p)) continue;

                var page = document.GetPage(p);
                string text = ExpandText(options.Text, p, total, date, file);
                Rectangle box = page.GetCropBox();

                // หน้าที่ถูก rotate: หมุนลายน้ำชดเชย ให้ตั้งตรงตามที่ผู้ใช้เห็น
                double angle = (options.Rotation - page.GetRotation()) * Math.PI / 180.0;
                float cos = (float)Math.Cos(angle);
                float sin = (float)Math.Sin(angle);

                var pdfCanvas = options.Behind
                    ? new PdfCanvas(page.NewContentStreamBefore(), page.GetResources(), document)
                    : new PdfCanvas(page.NewContentStreamAfter(), page.GetResources(), document);

                pdfCanvas.SaveState().SetExtGState(state);
                foreach (var (x, y, hAlign, vAlign) in Anchors(box, options, font, text))
                {
                    // หมุนทวนเข็มนาฬิการอบจุดวาง (x, y) — ผลเท่ากับ Canvas.ShowTextAligned(..., angle) แบบเดิม
                    pdfCanvas.AddXObjectWithTransformationMatrix(stamps.Get(text, hAlign, vAlign), cos, sin, -sin, cos, x, y);
                }
                pdfCanvas.RestoreState();
                pdfCanvas.Release();
                stamped++;
            }

            return stamped;
        }

        private static string ExpandText(string template, int page, int pages, string date, string file) =>
            template
                .Replace("{page}", page.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{pages}", pages.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{date}", date, StringComparison.Ordinal)
                .Replace("{file}", file, StringComparison.Ordinal);

        /// <summary>
        /// ลายน้ำ 1 ชุด = Form XObject ที่จัดวางข้อความ (รวม shaping ภาษาไทย) ครั้งเดียว แล้วทุกจุดวาง/ทุกหน้าอ้างถึงซ้ำ
        /// เก็บไว้แค่ชุดล่าสุด: ข้อความคงที่ = สร้างครั้งเดียวทั้งเอกสาร, มี {page} = สร้างครั้งเดียวต่อหน้า (ไม่สะสม memory)
        /// </summary>
        private sealed class StampCache(PdfDocument document, PdfFont font, WatermarkOptions options)
        {
            private (string Text, TextAlignment H, VerticalAlignment V) _key;
            private PdfFormXObject? _stamp;

            public PdfFormXObject Get(string text, TextAlignment hAlign, VerticalAlignment vAlign)
            {
                var key = (text, hAlign, vAlign);
                if (_stamp is null || !_key.Equals(key))
                {
                    _stamp = CreateStamp(text, hAlign, vAlign);
                    _key = key;
                }
                return _stamp;
            }

            /// <summary>
            /// วาดข้อความลง Form XObject โดยให้จุดวางอยู่ที่ (0, 0) ของ XObject — ข้อความยื่นไปทางไหนขึ้นกับ alignment
            /// BBox จึงกว้างพอทุกทิศ (เผื่อสระ/วรรณยุกต์บนล่าง) และเป็นแค่ขอบตัด ไม่ทำให้ไฟล์ใหญ่ขึ้น
            /// </summary>
            private PdfFormXObject CreateStamp(string text, TextAlignment hAlign, VerticalAlignment vAlign)
            {
                string[] lines = text.Split('\n');
                float width = lines.Max(l => font.GetWidth(l, options.FontSize));
                float halfWidth = width + options.FontSize * 2;
                float halfHeight = options.FontSize * (lines.Length + 2);
                var xObject = new PdfFormXObject(new Rectangle(-halfWidth, -halfHeight, halfWidth * 2, halfHeight * 2));
                xObject.MakeIndirect(document);   // object เดียวในไฟล์ ทุกหน้าอ้างถึงตัวเดียวกัน (ไม่ถูกคัดลอกซ้ำ)

                using var canvas = new LayoutCanvas(xObject, document);
                var paragraph = new Paragraph(text)
                    .SetFont(font)
                    .SetFontSize(options.FontSize)
                    .SetFontColor(options.Color)
                    .SetMultipliedLeading(1.0f)
                    .SetTextAlignment(hAlign);
                // overload ที่มี vertical alignment สำหรับ Paragraph ต้องระบุเลขหน้า (Canvas ของ XObject ไม่ใช้ค่านี้)
                canvas.ShowTextAligned(paragraph, 0, 0, 1, hAlign, vAlign, 0);
                return xObject;
            }
        }

        /// <summary>จุดวางข้อความตาม position (tile = หลายจุดเต็มหน้า) — ตรวจ position ทันที ไม่รอจนถึงตอนวนลูป</summary>
        private static IEnumerable<(float X, float Y, TextAlignment H, VerticalAlignment V)> Anchors(
            Rectangle box, WatermarkOptions o, PdfFont font, string text)
        {
            string position = o.Position.Trim().ToLowerInvariant();
            return position == "tile" ? TileAnchors(box, o, font, text) : [FixedAnchor(box, o, position)];
        }

        private static (float X, float Y, TextAlignment H, VerticalAlignment V) FixedAnchor(Rectangle box, WatermarkOptions o, string position)
        {
            float left = box.GetLeft() + o.Margin, right = box.GetRight() - o.Margin;
            float bottom = box.GetBottom() + o.Margin, top = box.GetTop() - o.Margin;
            float cx = box.GetLeft() + box.GetWidth() / 2, cy = box.GetBottom() + box.GetHeight() / 2;

            return position switch
            {
                "center" => (cx, cy, TextAlignment.CENTER, VerticalAlignment.MIDDLE),
                "top-left" => (left, top, TextAlignment.LEFT, VerticalAlignment.TOP),
                "top-center" => (cx, top, TextAlignment.CENTER, VerticalAlignment.TOP),
                "top-right" => (right, top, TextAlignment.RIGHT, VerticalAlignment.TOP),
                "middle-left" => (left, cy, TextAlignment.LEFT, VerticalAlignment.MIDDLE),
                "middle-right" => (right, cy, TextAlignment.RIGHT, VerticalAlignment.MIDDLE),
                "bottom-left" => (left, bottom, TextAlignment.LEFT, VerticalAlignment.BOTTOM),
                "bottom-center" => (cx, bottom, TextAlignment.CENTER, VerticalAlignment.BOTTOM),
                "bottom-right" => (right, bottom, TextAlignment.RIGHT, VerticalAlignment.BOTTOM),
                _ => throw new ArgumentException(Msg.F("Watermarker_BadPosition", o.Position)),
            };
        }

        /// <summary>วางข้อความซ้ำเต็มหน้าแบบอิฐ (แถวคี่เยื้องครึ่งช่อง)</summary>
        private static IEnumerable<(float X, float Y, TextAlignment H, VerticalAlignment V)> TileAnchors(
            Rectangle box, WatermarkOptions o, PdfFont font, string text)
        {
            string[] lines = text.Split('\n');
            string longest = lines.OrderByDescending(l => l.Length).First();
            float width = Math.Max(font.GetWidth(longest, o.FontSize), o.FontSize);
            float height = o.FontSize * lines.Length;
            float stepX = width + o.TileGap, stepY = height + o.TileGap;

            // เริ่มนอกขอบเล็กน้อย เพื่อให้ข้อความที่หมุนแล้วคลุมมุมหน้า
            for (float y = box.GetBottom() - stepY / 2; y < box.GetTop() + stepY; y += stepY)
            {
                int row = (int)Math.Round((y - box.GetBottom()) / stepY);
                float offset = row % 2 == 0 ? 0 : stepX / 2;
                for (float x = box.GetLeft() - stepX / 2 + offset; x < box.GetRight() + stepX; x += stepX)
                {
                    yield return (x, y, TextAlignment.CENTER, VerticalAlignment.MIDDLE);
                }
            }
        }

        // ------------------------------------------------------------------ fonts

        private static byte[]? LoadFont(string? fontFile, out int ttcIndex)
        {
            ttcIndex = -1;
            if (string.IsNullOrWhiteSpace(fontFile)) return null;

            string path = fontFile;
            // "C:\Windows\Fonts\msgothic.ttc,0" = ฟอนต์ตัวที่ 0 ในไฟล์ .ttc
            int comma = fontFile.LastIndexOf(',');
            if (comma > 0 && int.TryParse(fontFile[(comma + 1)..], out int index))
            {
                path = fontFile[..comma];
                ttcIndex = index;
            }
            if (!File.Exists(path)) throw new FileNotFoundException(Msg.F("Watermarker_FontFileMissing", path), path);
            if (path.EndsWith(".ttc", StringComparison.OrdinalIgnoreCase) && ttcIndex < 0) ttcIndex = 0;
            return File.ReadAllBytes(path);
        }

        private static PdfFont CreateFont(byte[]? fontBytes, int ttcIndex)
        {
            if (fontBytes == null) return PdfFontFactory.CreateFont(iText.IO.Font.Constants.StandardFonts.HELVETICA);

            var program = ttcIndex >= 0
                ? FontProgramFactory.CreateFont(fontBytes, ttcIndex, false)
                : FontProgramFactory.CreateFont(fontBytes, false);
            return PdfFontFactory.CreateFont(program, PdfEncodings.IDENTITY_H, PdfFontFactory.EmbeddingStrategy.PREFER_EMBEDDED);
        }

        /// <summary>เตือนถ้าฟอนต์ไม่มีตัวอักษรบางตัวในข้อความ (เช่น ใช้ฟอนต์อังกฤษกับข้อความไทย)</summary>
        private static void CheckGlyphs(WatermarkOptions options, byte[]? fontBytes, int ttcIndex)
        {
            var font = CreateFont(fontBytes, ttcIndex);
            var missing = options.Text
                .Where(c => !char.IsWhiteSpace(c) && !char.IsControl(c) && !char.IsSurrogate(c))
                .Distinct()
                .Where(c => !font.ContainsGlyph(c))
                .Take(10)
                .ToList();

            if (missing.Count > 0)
            {
                string hint = options.FontFile == null
                    ? Msg.Get("Watermarker_NoThaiInDefault")
                    : Msg.Get("Watermarker_ChooseOtherFont");
                throw new ArgumentException(Msg.F("Watermarker_MissingGlyphs", string.Join(" ", missing), hint));
            }
        }
    }
}
