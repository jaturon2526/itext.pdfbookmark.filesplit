using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using iText.Kernel.Colors;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Canvas.Parser;
using iText.Kernel.Pdf.Canvas.Parser.Data;
using iText.Kernel.Pdf.Canvas.Parser.Listener;
using iText.PdfCleanup;
using iText.PdfCleanup.Autosweep;
using itext.pdfbookmark.filesplit.IO;
using itext.pdfbookmark.filesplit.Logging;
using Rectangle = iText.Kernel.Geom.Rectangle;
using Vector = iText.Kernel.Geom.Vector;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf.Redaction
{
    public sealed class RedactOptions
    {
        public required string Input { get; init; }
        public string? Output { get; init; }
        public required RedactionRules Rules { get; init; }

        /// <summary>สีกล่องปิดของ regex (พื้นที่แต่ละกล่องกำหนดสีเองได้)</summary>
        public Color? Color { get; init; } = ColorConstants.BLACK;

        /// <summary>ไม่ลบข้อมูล แค่วาดกรอบให้เห็นตำแหน่งที่จะถูกปิด (แดง = พื้นที่, น้ำเงิน = regex)</summary>
        public bool Preview { get; init; }

        /// <summary>
        /// ไม่สร้างไฟล์ PDF — แค่หาจุดที่จะถูกปิด และดึงข้อความในจุดนั้นออกมาแสดง
        /// (ใช้ตรวจว่าพื้นที่/regex เลือกข้อความถูกต้อง โดยไม่ต้องมีหน้าจอ)
        /// </summary>
        public bool ListOnly { get; init; }

        /// <summary>
        /// หน้าที่ตรวจเมื่อใช้ --list / --preview (ค่าเริ่มต้น = หน้าแรก ให้ตรวจเร็ว) — null = ทุกหน้า
        /// ตอนลบจริงจะทำทุกหน้าเสมอ
        /// </summary>
        public ISet<int>? PreviewPages { get; init; } = new HashSet<int> { 1 };

        /// <summary>เก็บข้อความในแต่ละจุดที่ถูกปิดไว้ใน RedactFileResult.Items (สำหรับ --list / --report)</summary>
        public bool CollectText { get; init; }

        public int MaxDegreeOfParallelism { get; init; } = Environment.ProcessorCount;
    }

    /// <summary>จุดที่ถูกปิด 1 จุด — Region เป็นพิกัด PDF, Left/Top/Width/Height เป็นพิกัดมุมบนซ้าย (pt)</summary>
    public sealed record RedactItem(
        string File, int Page, string Type, string Rule,
        Rectangle Region, float Left, float Top, float Width, float Height,
        string Text);

    public sealed record RedactFileResult(
        string Input, string? Output, int AreaCount, int MatchCount, int Pages,
        IReadOnlyList<RedactItem> Items);

    public sealed record RedactResult(
        IReadOnlyList<RedactFileResult> Files,
        IReadOnlyList<(string File, string Error)> Failures,
        TimeSpan Elapsed);

    /// <summary>
    /// เซ็นเซอร์ PDF ด้วย iText pdfSweep — ลบข้อความ/รูป/เส้นในพื้นที่ออกจาก content stream จริง
    /// (ไม่ใช่แค่วาดกล่องดำทับ ข้อความเดิมจึง copy/ค้นหาไม่ได้อีก)
    /// </summary>
    public static class PdfRedactor
    {
        private const string AreaType = "area";
        private const string RegexType = "regex";

        /// <summary>จุดที่จะถูกปิด พร้อมชื่อกฎที่ทำให้ถูกเลือก</summary>
        private readonly record struct Hit(PdfCleanUpLocation Location, string Rule, string Type);

        public static RedactResult Run(RedactOptions options, CancellationToken cancellationToken = default)
        {
            var stopwatch = Stopwatch.StartNew();
            string suffix = options.Preview ? "_preview" : "_redacted";
            var jobs = PdfBatch.BuildJobs(options.Input, options.Output, suffix, writesOutput: !options.ListOnly);
            string mode = ModeName(options);
            AppLog.Info(Msg.F("Redactor_Start", mode, jobs.Count, options.Rules.Areas.Count, options.Rules.Patterns.Count));

            var results = new ConcurrentQueue<RedactFileResult>();
            var failures = PdfBatch.RunParallel(
                jobs,
                options.MaxDegreeOfParallelism,
                mode,
                job => job.Input,
                job =>
                {
                    var result = ProcessFile(job.Input, options.ListOnly ? null : job.Output, options);
                    results.Enqueue(result);
                    // ไม่เขียนข้อความที่ถูกปิดลง log (เป็นข้อมูลลับ) — บันทึกแค่จำนวน
                    AppLog.FileOnlyInfo(Msg.F("Redactor_File", mode, job.Input, result.AreaCount, result.MatchCount));
                },
                job =>
                {
                    if (!options.ListOnly) FileUtil.TryDelete(job.Output);
                },
                cancellationToken);

            return new RedactResult(results.OrderBy(r => r.Input, StringComparer.OrdinalIgnoreCase).ToList(), failures, stopwatch.Elapsed);
        }

        internal static string ModeName(RedactOptions options)
        {
            if (options.ListOnly) return "list";
            return options.Preview ? "preview" : "redact";
        }

        private static RedactFileResult ProcessFile(string input, string? output, RedactOptions options)
        {
            // โหมด list เปิดแบบอ่านอย่างเดียว ไม่เขียนไฟล์ใหม่
            if (output != null) FileUtil.EnsureParentFolder(output);
            using var document = output == null ? PdfDocuments.OpenRead(input) : PdfDocuments.OpenStamping(input, output);
            int pageCount = document.GetNumberOfPages();

            // --list / --preview ตรวจเฉพาะหน้าที่เลือก (ค่าเริ่มต้นหน้าแรก) เพื่อให้เห็นผลเร็ว
            ISet<int>? scope = options.ListOnly || options.Preview ? options.PreviewPages : null;

            var areaHits = FindAreaHits(document, input, options.Rules.Areas, scope);
            var matchHits = FindRegexHits(document, options.Rules.Patterns, options.Color, scope);

            var items = options.CollectText || options.ListOnly
                ? CollectItems(document, input, areaHits.Concat(matchHits))
                : [];

            if (output != null) ApplyToOutput(document, areaHits, matchHits, options.Preview);

            return new RedactFileResult(input, output, areaHits.Count, matchHits.Count, pageCount, items);
        }

        /// <summary>1) พื้นที่ที่ระบุ — แปลงพิกัดมุมบนซ้ายเป็นพิกัด PDF ของแต่ละหน้า</summary>
        private static List<Hit> FindAreaHits(PdfDocument document, string input, IReadOnlyList<RedactArea> areas, ISet<int>? scope)
        {
            var hits = new List<Hit>();
            int pageCount = document.GetNumberOfPages();
            foreach (var area in areas)
            {
                for (int p = 1; p <= pageCount; p++)
                {
                    if (PageRange.Contains(area.Pages, p) && PageRange.Contains(scope, p))
                    {
                        hits.Add(new Hit(new PdfCleanUpLocation(p, AreaRectangle(document.GetPage(p), area, input, p), area.Color), area.Source, AreaType));
                    }
                }
            }
            return hits;
        }

        private static Rectangle AreaRectangle(PdfPage page, RedactArea area, string input, int pageNumber)
        {
            if (page.GetRotation() % 360 != 0)
            {
                AppLog.FileOnlyWarn(Msg.F("Redactor_Rotated", Path.GetFileName(input), pageNumber, page.GetRotation()));
            }

            // แปลงพิกัดมุมบนซ้าย → พิกัด PDF (มุมล่างซ้าย) โดยอ้าง crop box (ส่วนที่เห็นจริง)
            Rectangle box = page.GetCropBox();
            return new Rectangle(box.GetLeft() + area.Left, box.GetTop() - area.Top - area.Height, area.Width, area.Height);
        }

        /// <summary>2) regex — ทีละรูปแบบ เพื่อรู้ว่าจุดไหนมาจากรูปแบบใด</summary>
        private static List<Hit> FindRegexHits(PdfDocument document, IReadOnlyList<(string Name, Regex Pattern)> patterns, Color? color, ISet<int>? scope)
        {
            var hits = new List<Hit>();
            int pageCount = document.GetNumberOfPages();
            foreach (var (name, pattern) in patterns)
            {
                // strategy เก็บสถานะระหว่างอ่าน จึงสร้างใหม่ต่อไฟล์ (ใช้ข้าม thread ไม่ได้)
                // NormalizedRegexCleanupStrategy matches on Thai-normalized text (RegexBasedCleanupStrategy misses broken Thai)
                var tools = new PdfAutoSweepTools(new NormalizedRegexCleanupStrategy(pattern, color));
                for (int p = 1; p <= pageCount; p++)
                {
                    if (!PageRange.Contains(scope, p)) continue;
                    hits.AddRange(tools.GetPdfCleanUpLocations(document.GetPage(p)).Select(location => new Hit(location, name, RegexType)));
                }
            }
            return hits;
        }

        /// <summary>3) ดึงข้อความในแต่ละจุด (ก่อนลบ) — อ่านตัวอักษรหน้าละครั้ง</summary>
        private static List<RedactItem> CollectItems(PdfDocument document, string input, IEnumerable<Hit> hits)
        {
            var items = new List<RedactItem>();
            var pageText = new Dictionary<int, List<(Rectangle Box, string Text)>>();
            foreach (var hit in hits.OrderBy(h => h.Location.GetPage()))
            {
                int p = hit.Location.GetPage();
                if (!pageText.TryGetValue(p, out var chars))
                {
                    chars = CollectCharacters(document.GetPage(p));
                    pageText[p] = chars;
                }

                Rectangle region = hit.Location.GetRegion();
                Rectangle box = document.GetPage(p).GetCropBox();
                items.Add(new RedactItem(
                    input, p, hit.Type, hit.Rule, region,
                    region.GetLeft() - box.GetLeft(),
                    box.GetTop() - region.GetTop(),
                    region.GetWidth(),
                    region.GetHeight(),
                    TextInside(chars, region)));
            }
            return items;
        }

        /// <summary>4) ลบจริง หรือวาดกรอบ (preview)</summary>
        private static void ApplyToOutput(PdfDocument document, List<Hit> areaHits, List<Hit> matchHits, bool preview)
        {
            if (preview)
            {
                DrawPreview(document, areaHits.Select(a => a.Location), ColorConstants.RED);
                DrawPreview(document, matchHits.Select(m => m.Location), ColorConstants.BLUE);
                return;
            }

            var all = areaHits.Concat(matchHits).Select(h => h.Location).ToList();
            if (all.Count > 0) PdfCleaner.CleanUp(document, all);
        }

        // ------------------------------------------------------------------ ดึงข้อความในกรอบ

        /// <summary>เก็บตัวอักษรทุกตัวในหน้าพร้อมกรอบ (อ่านหน้าละครั้ง ใช้ร่วมกันทุกจุดในหน้านั้น)</summary>
        private static List<(Rectangle Box, string Text)> CollectCharacters(PdfPage page)
        {
            var collector = new CharacterCollector();
            new PdfCanvasProcessor(collector).ProcessPageContent(page);
            return collector.Characters;
        }

        /// <summary>ตัวอักษรที่จุดกึ่งกลางอยู่ในกรอบ เรียงบนลงล่าง ซ้ายไปขวา ขึ้นบรรทัดใหม่เมื่อ baseline เปลี่ยน</summary>
        private static string TextInside(List<(Rectangle Box, string Text)> characters, Rectangle region)
        {
            var inside = characters
                .Where(c =>
                {
                    float cx = c.Box.GetLeft() + c.Box.GetWidth() / 2;
                    float cy = c.Box.GetBottom() + c.Box.GetHeight() / 2;
                    return cx >= region.GetLeft() && cx <= region.GetRight() && cy >= region.GetBottom() && cy <= region.GetTop();
                })
                .ToList();
            if (inside.Count == 0) return "";

            // จัดกลุ่มเป็นบรรทัด: ตัวที่ baseline ห่างกันไม่เกินครึ่งความสูงตัวอักษรถือเป็นบรรทัดเดียวกัน
            var lines = new List<List<(Rectangle Box, string Text)>>();
            foreach (var c in inside.OrderByDescending(c => c.Box.GetBottom()))
            {
                var line = lines.FirstOrDefault(l => Math.Abs(l[0].Box.GetBottom() - c.Box.GetBottom()) <= Math.Max(1f, c.Box.GetHeight() * 0.5f));
                if (line == null)
                {
                    line = new List<(Rectangle, string)>();
                    lines.Add(line);
                }
                line.Add(c);
            }

            var sb = new StringBuilder();
            foreach (var line in lines)
            {
                if (sb.Length > 0) sb.Append('\n');
                float? lastRight = null;
                foreach (var c in line.OrderBy(c => c.Box.GetLeft()))
                {
                    // ช่องว่างที่ไม่ได้อยู่ใน PDF เป็นตัวอักษร (เว้นระยะด้วยตำแหน่ง)
                    if (lastRight != null && c.Box.GetLeft() - lastRight > c.Box.GetHeight() * 0.25f && sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
                    sb.Append(c.Text);
                    lastRight = c.Box.GetRight();
                }
            }
            // same Thai fix as the regex search, so --list / --report show the text the regex matched
            return ThaiTextNormalizer.Normalize(sb.ToString()).Trim();
        }

        private sealed class CharacterCollector : IEventListener
        {
            public List<(Rectangle Box, string Text)> Characters { get; } = new();

            public void EventOccurred(IEventData data, EventType type)
            {
                if (type != EventType.RENDER_TEXT || data is not TextRenderInfo info) return;

                foreach (var ch in info.GetCharacterRenderInfos())
                {
                    string text = ch.GetText();
                    if (string.IsNullOrEmpty(text)) continue;

                    Vector d = ch.GetDescentLine().GetStartPoint();
                    Vector a = ch.GetAscentLine().GetEndPoint();
                    float x1 = Math.Min(d.Get(Vector.I1), a.Get(Vector.I1));
                    float x2 = Math.Max(d.Get(Vector.I1), a.Get(Vector.I1));
                    float y1 = Math.Min(d.Get(Vector.I2), a.Get(Vector.I2));
                    float y2 = Math.Max(d.Get(Vector.I2), a.Get(Vector.I2));
                    Characters.Add((new Rectangle(x1, y1, Math.Max(x2 - x1, 0.1f), Math.Max(y2 - y1, 0.1f)), text));
                }
            }

            public ICollection<EventType> GetSupportedEvents() => new HashSet<EventType> { EventType.RENDER_TEXT };
        }

        // ------------------------------------------------------------------ helpers

        private static void DrawPreview(PdfDocument document, IEnumerable<PdfCleanUpLocation> locations, Color color)
        {
            foreach (var location in locations)
            {
                var canvas = new PdfCanvas(document.GetPage(location.GetPage()));
                canvas.SaveState()
                      .SetStrokeColor(color)
                      .SetLineWidth(1f)
                      .Rectangle(location.GetRegion())
                      .Stroke()
                      .RestoreState();
                canvas.Release();
            }
        }
    }
}
