using System.Globalization;
using System.Text;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;
using iText.Kernel.Pdf.Canvas.Parser.Data;
using iText.Kernel.Pdf.Canvas.Parser.Listener;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf
{
    /// <summary>บรรทัดข้อความ 1 บรรทัดพร้อมกรอบ (หน่วย point, วัดจากมุมบนซ้ายของ CropBox)</summary>
    public sealed record ProbeLine(float Left, float Top, float Width, float Height, string Text);

    /// <summary>ผล probe ของ 1 หน้า: บรรทัดข้อความ + (ถ้าระบุ --region) ข้อความในกรอบและค่าที่จับได้</summary>
    public sealed record ProbePage(int Page, float Width, float Height, int Rotation, IReadOnlyList<ProbeLine> Lines, string? RegionText, string? Value);

    /// <summary>
    /// split --probe: แสดงข้อความและพิกัดของแต่ละบรรทัด เพื่อหาค่า --region โดยไม่ต้องเดา
    /// พิกัดที่แสดงใช้ระบบเดียวกับ --region (left,top,width,height จากมุมบนซ้าย) คัดลอกไปใช้ได้ทันที
    /// </summary>
    public static class SplitTextProbe
    {
        /// <summary>จำนวนหน้าสูงสุดที่ probe ได้ต่อครั้ง (กันพิมพ์ทั้งไฟล์หลายหมื่นหน้าออกจอ)</summary>
        public const int MaxPages = 50;

        /// <param name="inputFile">ไฟล์ PDF</param>
        /// <param name="pageSpec">ช่วงหน้าแบบ "1-3,5" (ว่าง = หน้า 1) — แสดงไม่เกิน <see cref="MaxPages"/> หน้า</param>
        /// <param name="region">กรอบที่จะทดสอบอ่าน (null = แสดงเฉพาะบรรทัดข้อความ)</param>
        /// <param name="settings">ถ้าระบุ จะแสดงค่าที่จับได้จาก --match / --strip ด้วย</param>
        public static List<ProbePage> Run(string inputFile, string? pageSpec, TextRegion? region, TextSplitSettings? settings)
        {
            var pages = PageRange.ParseOrAll(string.IsNullOrWhiteSpace(pageSpec) ? "1" : pageSpec);
            using var document = PdfDocuments.OpenRead(inputFile);
            int total = document.GetNumberOfPages();
            var selected = Enumerable.Range(1, total).Where(p => PageRange.Contains(pages, p)).Take(MaxPages).ToList();
            if (selected.Count == 0) throw new ArgumentException(Msg.F("TextSplit_ProbeNoPages", total));

            var result = new List<ProbePage>(selected.Count);
            foreach (int number in selected)
            {
                var page = document.GetPage(number);
                Rectangle box = page.GetCropBox();
                string? regionText = region is null ? null : SplitTextPlanner.ReadRegionText(page, region);
                string? value = settings?.ExtractValue(regionText);
                result.Add(new ProbePage(number, box.GetWidth(), box.GetHeight(), page.GetRotation(), ReadLines(page, box), regionText, value));
            }
            return result;
        }

        /// <summary>พิมพ์ผล probe ในหน่วยที่ผู้ใช้เลือก</summary>
        /// <param name="fieldFileForm">true = แต่ละบรรทัดเป็นรูปแบบไฟล์ field ของ extract (<c>page:left,top,width,height | ข้อความ</c>) คัดลอกไปแก้ข้อความเป็นชื่อ field ได้ทันที</param>
        public static void Print(IReadOnlyList<ProbePage> pages, float unitScale, string unit, TextWriter output, bool fieldFileForm = false)
        {
            foreach (var page in pages)
            {
                output.WriteLine(Msg.F("TextSplit_ProbePage", page.Page, Format(page.Width / unitScale), Format(page.Height / unitScale), unit, page.Rotation));
                string prefix = fieldFileForm ? page.Page.ToString(CultureInfo.InvariantCulture) + ":" : "";
                foreach (var line in page.Lines)
                {
                    output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"  {prefix}{Format(line.Left / unitScale)},{Format(line.Top / unitScale)},{Format(line.Width / unitScale)},{Format(line.Height / unitScale)}  | {line.Text}"));
                }
                if (page.RegionText != null)
                {
                    output.WriteLine(Msg.F("TextSplit_ProbeRegion", page.RegionText.ReplaceLineEndings(" ").Trim()));
                    output.WriteLine(Msg.F("TextSplit_ProbeValue", page.Value ?? Msg.Get("TextSplit_ProbeNoValue")));
                }
            }
        }

        private static string Format(float value) => value.ToString("0.#", CultureInfo.InvariantCulture);

        private static List<ProbeLine> ReadLines(PdfPage page, Rectangle box)
        {
            var collector = new PieceCollector();
            new PdfCanvasProcessor(collector).ProcessPageContent(page);
            var pieces = collector.Pieces;

            var lines = new List<ProbeLine>();
            foreach (var line in ThaiLineBuilder.Build(pieces))
            {
                string text = ThaiTextNormalizer.Normalize(ThaiLineBuilder.JoinLine(pieces, line)).Trim();
                if (text.Length == 0) continue;

                float left = line.Min(i => pieces[i].Left);
                float right = line.Max(i => pieces[i].Right);
                float top = line.Max(i => pieces[i].Top);
                float bottom = line.Min(i => pieces[i].Bottom);
                lines.Add(new ProbeLine(left - box.GetLeft(), box.GetTop() - top, right - left, top - bottom, text));
            }
            return lines;
        }

        /// <summary>Every glyph of the page in content-stream order (Thai reading order is rebuilt by <see cref="ThaiLineBuilder"/>).</summary>
        private sealed class PieceCollector : IEventListener
        {
            private int _chunk;

            public List<LinePiece> Pieces { get; } = [];

            public void EventOccurred(IEventData data, EventType type)
            {
                if (data is TextRenderInfo info) Pieces.AddRange(LinePiece.FromTextRenderInfo(info, _chunk++));
            }

            public ICollection<EventType> GetSupportedEvents() => [EventType.RENDER_TEXT];
        }
    }
}
