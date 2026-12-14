using System.Globalization;
using System.Net;
using System.Text;
using iText.Kernel.Colors;
using iText.Kernel.Pdf.Canvas.Parser;
using iText.Kernel.Pdf.Canvas.Parser.Data;
using iText.Kernel.Pdf.Canvas.Parser.Listener;
using itext.pdfbookmark.filesplit.Logging;
// ไม่ import iText.Kernel.Geom ทั้ง namespace เพราะมีคลาส Path ชนกับ System.IO.Path
using Matrix = iText.Kernel.Geom.Matrix;
using Rectangle = iText.Kernel.Geom.Rectangle;
using Vector = iText.Kernel.Geom.Vector;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf
{
    /// <summary>
    /// แปลง PDF เป็น HTML โดยดึงข้อความด้วย PdfCanvasProcessor แล้ววางแบบ absolute ตามตำแหน่งเดิม
    /// ข้อจำกัด: ไม่มีรูปภาพ/เส้น/พื้นหลัง, ใช้ฟอนต์ของเครื่องที่เปิดดู (ไม่ฝังฟอนต์จาก PDF),
    /// ไม่รองรับหน้าที่ถูก rotate และข้อความเอียง
    /// </summary>
    public static class PdfToHtmlConverter
    {
        public static int Convert(string inputFile, string outputFile, ISet<int>? pages)
        {
            if (!File.Exists(inputFile))
            {
                throw new FileNotFoundException(Msg.F("Splitter_InputMissing", inputFile), inputFile);
            }

            AppLog.Info(Msg.F("Html_Start", inputFile));

            using var document = PdfDocuments.OpenRead(inputFile);
            int totalPages = document.GetNumberOfPages();

            var html = new StringBuilder();
            AppendHeader(html, Path.GetFileNameWithoutExtension(inputFile));

            int converted = 0;
            for (int pageNumber = 1; pageNumber <= totalPages; pageNumber++)
            {
                if (!PageRange.Contains(pages, pageNumber)) continue;

                var page = document.GetPage(pageNumber);
                Rectangle box = page.GetCropBox();

                var listener = new TextChunkListener();
                new PdfCanvasProcessor(listener).ProcessPageContent(page);

                if (page.GetRotation() % 360 != 0)
                {
                    AppLog.Warn(Msg.F("Html_Rotated", pageNumber, page.GetRotation()));
                }

                AppendPage(html, pageNumber, box, listener.GetMergedChunks());
                converted++;
            }

            html.AppendLine("</body>").AppendLine("</html>");

            string? folder = Path.GetDirectoryName(outputFile);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            File.WriteAllText(outputFile, html.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            AppLog.Info(Msg.F("Html_Done", converted, totalPages, outputFile));
            return converted;
        }

        private static void AppendHeader(StringBuilder html, string title)
        {
            html.AppendLine("<!DOCTYPE html>")
                .AppendLine("<html>")
                .AppendLine("<head>")
                .AppendLine("<meta charset=\"utf-8\">")
                .Append("<title>").Append(WebUtility.HtmlEncode(title)).AppendLine("</title>")
                .AppendLine("<style>")
                .AppendLine("body{margin:0;padding:16px;background:#e5e5e5;}")
                .AppendLine(".page{position:relative;margin:0 auto 16px auto;background:#fff;box-shadow:0 1px 4px rgba(0,0,0,.3);overflow:hidden;}")
                .AppendLine(".page span{position:absolute;white-space:pre;line-height:1;transform-origin:0 0;}")
                .AppendLine("@media print{body{padding:0;background:none}.page{margin:0;box-shadow:none;page-break-after:always}}")
                .AppendLine("</style>")
                .AppendLine("</head>")
                .AppendLine("<body>");
        }

        private static void AppendPage(StringBuilder html, int pageNumber, Rectangle box, IReadOnlyList<HtmlTextChunk> chunks)
        {
            html.Append("<div class=\"page\" id=\"page-").Append(pageNumber)
                .Append("\" style=\"width:").Append(F(box.GetWidth())).Append("pt;height:").Append(F(box.GetHeight())).AppendLine("pt\">");

            foreach (var c in chunks)
            {
                // PDF วัดจากมุมล่างซ้าย, HTML วัดจากมุมบนซ้าย; ประมาณ baseline ที่ 80% ของขนาดฟอนต์
                float left = c.X - box.GetLeft();
                float top = box.GetTop() - c.BaselineY - c.FontSize * 0.8f;

                html.Append("<span style=\"left:").Append(F(left)).Append("pt;top:").Append(F(top))
                    .Append("pt;font-size:").Append(F(c.FontSize)).Append("pt;font-family:").Append(CssFontFamily(c.FontFamily));
                if (c.Bold) html.Append(";font-weight:bold");
                if (c.Italic) html.Append(";font-style:italic");
                if (c.Color != null && c.Color != "#000000") html.Append(";color:").Append(c.Color);
                html.Append("\">").Append(WebUtility.HtmlEncode(c.Text)).AppendLine("</span>");
            }

            html.AppendLine("</div>");
        }

        private static string CssFontFamily(string family)
        {
            string safe = new string(family.Where(ch => char.IsLetterOrDigit(ch) || ch == ' ' || ch == '-' || ch == '_').ToArray());
            return safe.Length > 0 ? $"'{safe}',sans-serif" : "sans-serif";
        }

        private static string F(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);

        internal sealed class HtmlTextChunk
        {
            public required string Text { get; set; }
            public float X { get; init; }
            public float EndX { get; set; }
            public float BaselineY { get; init; }
            public float FontSize { get; init; }
            public required string FontFamily { get; init; }
            public bool Bold { get; init; }
            public bool Italic { get; init; }
            public string? Color { get; init; }

            public bool SameStyle(HtmlTextChunk other) =>
                Math.Abs(FontSize - other.FontSize) < 0.1f
                && FontFamily == other.FontFamily
                && Bold == other.Bold && Italic == other.Italic
                && Color == other.Color;
        }

        /// <summary>เก็บข้อความทีละชิ้นจาก content stream พร้อมตำแหน่งและรูปแบบฟอนต์</summary>
        private sealed class TextChunkListener : IEventListener
        {
            private readonly List<HtmlTextChunk> _chunks = new();

            public void EventOccurred(IEventData data, EventType type)
            {
                if (type != EventType.RENDER_TEXT || data is not TextRenderInfo info) return;

                string text = info.GetText();
                if (string.IsNullOrEmpty(text)) return;

                Vector start = info.GetBaseline().GetStartPoint();
                Vector end = info.GetBaseline().GetEndPoint();

                // ขนาดฟอนต์จริง = Tf × scale แนวตั้งของ (text matrix × CTM)
                Matrix m = info.GetTextMatrix().Multiply(info.GetGraphicsState().GetCtm());
                float scaleY = MathF.Sqrt(m.Get(Matrix.I21) * m.Get(Matrix.I21) + m.Get(Matrix.I22) * m.Get(Matrix.I22));
                float fontSize = info.GetFontSize() * scaleY;
                if (fontSize <= 0.1f)
                {
                    fontSize = Math.Max(1f, info.GetAscentLine().GetStartPoint().Get(Vector.I2) - info.GetDescentLine().GetStartPoint().Get(Vector.I2));
                }

                string fontName = GetFontName(info);
                string lower = fontName.ToLowerInvariant();

                _chunks.Add(new HtmlTextChunk
                {
                    Text = text,
                    X = start.Get(Vector.I1),
                    EndX = end.Get(Vector.I1),
                    BaselineY = start.Get(Vector.I2),
                    FontSize = fontSize,
                    FontFamily = StripStyle(fontName),
                    Bold = lower.Contains("bold", StringComparison.Ordinal) || lower.Contains("black", StringComparison.Ordinal) || lower.Contains("heavy", StringComparison.Ordinal),
                    Italic = lower.Contains("italic", StringComparison.Ordinal) || lower.Contains("oblique", StringComparison.Ordinal),
                    Color = ToCssColor(info.GetFillColor()),
                });
            }

            public ICollection<EventType> GetSupportedEvents() => new HashSet<EventType> { EventType.RENDER_TEXT };

            /// <summary>รวมชิ้นข้อความที่อยู่บรรทัดเดียวกัน ติดกัน และรูปแบบเหมือนกัน เพื่อลดจำนวน span</summary>
            public List<HtmlTextChunk> GetMergedChunks()
            {
                var merged = new List<HtmlTextChunk>();
                foreach (var chunk in _chunks)
                {
                    var last = merged.Count > 0 ? merged[^1] : null;
                    if (last != null
                        && last.SameStyle(chunk)
                        && Math.Abs(last.BaselineY - chunk.BaselineY) < chunk.FontSize * 0.1f)
                    {
                        float gap = chunk.X - last.EndX;
                        if (gap > -chunk.FontSize * 0.2f && gap < chunk.FontSize * 0.6f)
                        {
                            bool needSpace = gap > chunk.FontSize * 0.15f
                                             && !last.Text.EndsWith(' ') && !chunk.Text.StartsWith(' ');
                            last.Text += (needSpace ? " " : "") + chunk.Text;
                            last.EndX = chunk.EndX;
                            continue;
                        }
                    }
                    merged.Add(chunk);
                }
                return merged;
            }

            private static string GetFontName(TextRenderInfo info)
            {
                try
                {
                    string? name = info.GetFont()?.GetFontProgram()?.GetFontNames()?.GetFontName();
                    if (string.IsNullOrEmpty(name)) return "";
                    int plus = name.IndexOf('+', StringComparison.Ordinal);                 // ตัด subset prefix เช่น "ABCDEF+Tahoma"
                    return plus == 6 ? name[(plus + 1)..] : name;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // fault barrier: ฟอนต์ใน PDF เสีย/อ่านชื่อไม่ได้ (iText โยนได้หลายชนิด) → ใช้ฟอนต์เริ่มต้นของเบราว์เซอร์แทน
                    AppLog.FileOnlyWarn(Msg.F("Html_FontNameFailed", ex.Message));
                    return "";
                }
            }

            private static string StripStyle(string fontName)
            {
                // "Tahoma-Bold" / "Tahoma,Bold" → "Tahoma"
                int cut = fontName.IndexOfAny(['-', ',']);
                return cut > 0 ? fontName[..cut] : fontName;
            }

            private static string? ToCssColor(Color? color)
            {
                if (color == null) return null;
                float[] v = color.GetColorValue();

                (float r, float g, float b) rgb = color switch
                {
                    DeviceCmyk when v.Length >= 4 => ((1 - v[0]) * (1 - v[3]), (1 - v[1]) * (1 - v[3]), (1 - v[2]) * (1 - v[3])),
                    _ when v.Length >= 3 => (v[0], v[1], v[2]),
                    _ when v.Length == 1 => (v[0], v[0], v[0]),
                    _ => (0f, 0f, 0f),     // pattern / separation ฯลฯ → ใช้สีดำ
                };

                static int C(float x) => (int)Math.Round(Math.Clamp(x, 0f, 1f) * 255);
                return $"#{C(rgb.r):X2}{C(rgb.g):X2}{C(rgb.b):X2}";
            }
        }
    }
}
