using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Canvas.Parser.Data;
using iText.Kernel.Pdf.Canvas.Parser.Filter;
using iText.Kernel.Pdf.Canvas.Parser.Listener;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf
{
    /// <summary>
    /// วางแผนแยกไฟล์จากข้อความในกรอบ (split --split-by text) แทนการอ่าน bookmark
    ///
    /// 1. อ่านข้อความเฉพาะในกรอบของทุกหน้าแบบ parallel: แบ่งหน้าเป็นช่วง (PagesPerRange)
    ///    แต่ละช่วงเปิด PdfDocument + RegionTextReader ของตัวเอง (ไม่ thread-safe) แล้วปิดเพื่อคืนหน่วยความจำ
    /// 2. ได้ค่าของแต่ละหน้า (เช่น เลขที่บัญชี) เก็บใน array ตามเลขหน้า = index ใน memory
    /// 3. จัดกลุ่มหน้า (TextPageGrouper) แล้วสร้าง SplitJob ให้ขั้นเขียนไฟล์เดิมใช้ต่อ
    /// </summary>
    internal static class SplitTextPlanner
    {
        private const int MinPagesPerRange = 200;
        private const int MaxPagesPerRange = 2000;
        private const int RangesPerThread = 4;
        private static readonly TimeSpan ProgressInterval = TimeSpan.FromSeconds(5);

        public static SplitPlan CreatePlan(string inputFile, TextSplitSettings settings, int threads, CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();
            int totalPages;
            using (var document = PdfDocuments.OpenRead(inputFile))
            {
                totalPages = document.GetNumberOfPages();
            }

            string?[] values = ReadValues(inputFile, totalPages, settings, threads, cancellationToken);
            var grouping = TextPageGrouper.Group(values, settings.Mode);

            AppLog.Info(Msg.F("TextSplit_Scanned", totalPages, grouping.MatchedPages, grouping.Groups.Count, stopwatch.Elapsed.TotalSeconds));
            if (grouping.LeadingPagesSkipped > 0)
            {
                AppLog.Info(Msg.F("TextSplit_LeadingSkipped", grouping.LeadingPagesSkipped));
            }
            if (grouping.Groups.Count == 0)
            {
                AppLog.Warn(Msg.Get("TextSplit_NoMatch"));
            }

            var names = new SplitFileNames(grouping.Groups.Count);
            var jobs = grouping.Groups
                .Select((g, i) => new SplitJob(i + 1, g.Value, names.Next(g.Value, i + 1), g.StartPage, g.EndPage))
                .ToList();
            if (names.RenamedCount > 0) AppLog.Warn(Msg.F("TextSplit_Renamed", names.RenamedCount));

            return new SplitPlan(totalPages, grouping.MatchedPages, jobs, grouping.LeadingPagesSkipped, names.RenamedCount, stopwatch.Elapsed)
            {
                Source = SplitPlanSource.Text,
            };
        }

        /// <summary>ค่าในกรอบของทุกหน้า (index 0 = หน้า 1)</summary>
        internal static string?[] ReadValues(string inputFile, int totalPages, TextSplitSettings settings, int threads, CancellationToken cancellationToken)
        {
            var values = new string?[totalPages];
            int pagesPerRange = PagesPerRange(totalPages, threads);
            var ranges = Enumerable.Range(0, (totalPages + pagesPerRange - 1) / pagesPerRange)
                .Select(i => (Start: i * pagesPerRange + 1, End: Math.Min(totalPages, (i + 1) * pagesPerRange)))
                .ToList();
            int done = 0;
            int rotated = 0;
            var timer = Stopwatch.StartNew();

            using (new Timer(_ => AppLog.Info(Msg.F("TextSplit_Progress", Volatile.Read(ref done), totalPages, timer.Elapsed)), null, ProgressInterval, ProgressInterval))
            {
                try
                {
                    Parallel.ForEach(
                        Partitioner.Create(ranges, EnumerablePartitionerOptions.NoBuffering),
                        new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(threads, 1, 256), CancellationToken = cancellationToken },
                        range =>
                        {
                            using var document = PdfDocuments.OpenRead(inputFile);
                            var reader = new RegionTextReader();
                            for (int page = range.Start; page <= range.End; page++)
                            {
                                cancellationToken.ThrowIfCancellationRequested();
                                var pdfPage = document.GetPage(page);
                                if (pdfPage.GetRotation() % 360 != 0) Interlocked.Increment(ref rotated);
                                values[page - 1] = settings.ExtractValue(reader.Read(pdfPage, settings.Region));
                                Interlocked.Increment(ref done);
                            }
                        });
                }
                catch (AggregateException ex) when (ex.InnerExceptions.Count > 0)
                {
                    // ให้ผู้เรียกได้ exception จริง (เช่น RegexMatchTimeoutException, PdfException) ไม่ใช่ AggregateException
                    ExceptionDispatchInfo.Capture(ex.InnerExceptions[0]).Throw();
                }
            }

            if (rotated > 0) AppLog.Warn(Msg.F("TextSplit_Rotated", rotated));
            return values;
        }

        /// <summary>
        /// จำนวนหน้าต่อช่วงงาน: ช่วงยาว = เปิดเอกสารน้อยครั้งและ cache ฟอนต์อยู่นาน แต่ต้องมีอย่างน้อย
        /// RangesPerThread ช่วงต่อ thread เพื่อให้ทุก thread มีงานจนจบ (ไม่ค้างช่วงสุดท้ายช่วงเดียว)
        /// </summary>
        internal static int PagesPerRange(int totalPages, int threads) =>
            Math.Clamp(totalPages / (Math.Max(1, threads) * RangesPerThread), MinPagesPerRange, MaxPagesPerRange);

        /// <summary>ข้อความเฉพาะในกรอบของหน้าเดียว (ใช้กับ --probe) — ผลเหมือน <see cref="RegionTextReader.Read"/> ทุกประการ</summary>
        internal static string ReadRegionText(PdfPage page, TextRegion region) => new RegionTextReader().Read(page, region);

        /// <summary>
        /// อ่านข้อความในกรอบทีละหน้าโดยใช้ PdfCanvasProcessor ตัวเดียวตลอดช่วงหน้า:
        /// processor เก็บ cache ฟอนต์ (cachedFonts) ไว้ใน instance — PdfTextExtractor.GetTextFromPage สร้างใหม่ทุกหน้า
        /// จึงต้อง parse ฟอนต์/ToUnicode CMap ซ้ำทุกหน้า และรับเฉพาะ RENDER_TEXT (ไม่สร้าง event ของเส้น/รูปที่ไม่ได้ใช้)
        /// ใช้กับ PdfDocument เดียวและ thread เดียวเท่านั้น (PdfCanvasProcessor ไม่ thread-safe)
        /// </summary>
        internal sealed class RegionTextReader : IEventListener
        {
            private static readonly ICollection<EventType> TextOnly = [EventType.RENDER_TEXT];
            private readonly PdfCanvasProcessor _processor;
            private readonly IXObjectDoHandler _formHandler;
            private readonly Dictionary<FormKey, List<TextRenderInfo>> _formRegionText = [];
            private readonly List<List<TextRenderInfo>> _recording = [];
            private List<LinePiece>? _pieces;
            private int _chunk;
            private TextRegionEventFilter? _filter;
            private Rectangle? _rect;

            public RegionTextReader()
            {
                _processor = new PdfCanvasProcessor(this);
                _formHandler = _processor.RegisterXObjectDoHandler(PdfName.Form, new CachedFormHandler(this));
            }

            /// <summary>จำนวนครั้งที่ใช้ข้อความของ Form XObject จาก cache แทนการ parse ใหม่ (ใช้ในเทสต์)</summary>
            public int CachedFormHits { get; private set; }

            /// <summary>
            /// ข้อความที่ baseline ตัดกับกรอบ: บรรทัดเรียงตามการอ่านภาษาไทย (<see cref="ThaiLineBuilder"/>: สระบน/ล่าง
            /// และวรรณยุกต์ตามพยัญชนะของมัน, ตัดตัวหนาแบบวาดซ้ำ) คั่นด้วยขึ้นบรรทัดใหม่ แล้วแก้อักษรไทยที่เพี้ยน (ThaiTextNormalizer)
            /// </summary>
            public string Read(PdfPage page, TextRegion region)
            {
                _rect = ToRectangle(page, region);
                _filter = new TextRegionEventFilter(_rect);
                _pieces = [];
                try
                {
                    _processor.Reset();   // ล้าง graphics state ของหน้าก่อน แต่ cache ฟอนต์ยังอยู่
                    _processor.ProcessPageContent(page);
                    var pieces = _pieces;
                    return ThaiTextNormalizer.Normalize(string.Join('\n', ThaiLineBuilder.Build(pieces).Select(line => ThaiLineBuilder.JoinLine(pieces, line))));
                }
                finally
                {
                    _pieces = null;
                    _filter = null;
                }
            }

            public void EventOccurred(IEventData data, EventType type)
            {
                if (_pieces is null || _filter is null || !_filter.Accept(data, type) || data is not TextRenderInfo info) return;
                if (_recording.Count > 0)
                {
                    info.PreserveGraphicsState();   // เก็บไว้ใช้ซ้ำหลัง processor ทำ event นี้เสร็จ
                    foreach (var list in _recording) list.Add(info);
                }
                _pieces.AddRange(LinePiece.FromTextRenderInfo(info, _chunk++));
            }

            public ICollection<EventType> GetSupportedEvents() => TextOnly;

            /// <summary>
            /// Form XObject เดียวกันที่วาดด้วย CTM, text state และกรอบเดียวกัน ให้ข้อความตำแหน่งเดิมทุกครั้ง
            /// ครั้งแรก parse ตามปกติแล้วจำข้อความที่ตกในกรอบไว้ ครั้งต่อไปใช้ข้อความที่จำไว้แทนการ parse ใหม่
            /// (ไฟล์ statement จริงมีพื้นหลัง 561 KB ที่ทุกหน้าเรียกซ้ำ กินเวลาส่วนใหญ่ของการอ่าน)
            /// </summary>
            private readonly record struct FormKey(
                int ObjNumber, int Generation,
                float A, float B, float C, float D, float E, float F,
                int FontObj, float FontSize, float CharSpacing, float WordSpacing, float HorizontalScaling, float Leading, float Rise,
                float X, float Y, float Width, float Height);

            private FormKey? KeyOf(PdfStream form)
            {
                var reference = form.GetIndirectReference();
                if (reference is null || _rect is null) return null;
                var gs = _processor.GetGraphicsState();
                Matrix ctm = gs.GetCtm();
                int fontObj = gs.GetFont()?.GetPdfObject()?.GetIndirectReference()?.GetObjNumber() ?? 0;
                return new FormKey(reference.GetObjNumber(), reference.GetGenNumber(),
                    ctm.Get(Matrix.I11), ctm.Get(Matrix.I12), ctm.Get(Matrix.I21), ctm.Get(Matrix.I22), ctm.Get(Matrix.I31), ctm.Get(Matrix.I32),
                    fontObj, gs.GetFontSize(), gs.GetCharSpacing(), gs.GetWordSpacing(), gs.GetHorizontalScaling(), gs.GetLeading(), gs.GetTextRise(),
                    _rect.GetX(), _rect.GetY(), _rect.GetWidth(), _rect.GetHeight());
            }

            private sealed class CachedFormHandler(RegionTextReader owner) : IXObjectDoHandler
            {
                public void HandleXObject(PdfCanvasProcessor processor, Stack<CanvasTag> canvasTagHierarchy, PdfStream stream, PdfName xObjectName)
                {
                    FormKey? key = owner.KeyOf(stream);
                    if (key is { } known && owner._formRegionText.TryGetValue(known, out var cached))
                    {
                        owner.CachedFormHits++;
                        foreach (var info in cached) owner.EventOccurred(info, EventType.RENDER_TEXT);
                        return;
                    }

                    var recorded = new List<TextRenderInfo>();
                    owner._recording.Add(recorded);
                    try
                    {
                        owner._formHandler.HandleXObject(processor, canvasTagHierarchy, stream, xObjectName);
                    }
                    finally
                    {
                        owner._recording.RemoveAt(owner._recording.Count - 1);
                    }
                    if (key is { } learned) owner._formRegionText[learned] = recorded;
                }
            }
        }

        /// <summary>กรอบจากมุมบนซ้ายของ CropBox → พิกัด PDF (มุมล่างซ้าย)</summary>
        internal static Rectangle ToRectangle(PdfPage page, TextRegion region)
        {
            Rectangle box = page.GetCropBox();
            return new Rectangle(box.GetLeft() + region.Left, box.GetTop() - region.Top - region.Height, region.Width, region.Height);
        }
    }
}
