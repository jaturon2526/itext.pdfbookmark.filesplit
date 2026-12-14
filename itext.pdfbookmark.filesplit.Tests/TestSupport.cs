using System.Runtime.CompilerServices;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Navigation;
using iText.Layout;
using iText.Layout.Element;
using itext.pdfbookmark.filesplit.Cli;
using itext.pdfbookmark.filesplit.Commands;

// AppLog / Console เป็น static ที่ทุกคำสั่งใช้ร่วมกัน → รันเทสต์ทีละตัว ไม่ให้ log ของเทสต์หนึ่งไปปนอีกเทสต์
[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]

namespace itext.pdfbookmark.filesplit.Tests
{
    /// <summary>ตั้งค่าก่อนเทสต์แรกรัน: ให้ config / log / license ไปอยู่ในโฟลเดอร์ชั่วคราว ไม่แตะ ProgramData ของเครื่องจริง</summary>
    internal static class TestEnvironment
    {
        public static string Home { get; } = Path.Combine(Path.GetTempPath(), "itext-utils-tests-" + Guid.NewGuid().ToString("N"));

        [ModuleInitializer]
        internal static void Initialize()
        {
            Directory.CreateDirectory(Home);
            Environment.SetEnvironmentVariable(Config.AppPaths.HomeEnvironmentVariable, Home);
        }
    }

    /// <summary>โฟลเดอร์ชั่วคราวต่อเทสต์ — ลบทิ้งเมื่อจบ</summary>
    internal sealed class TempDir : IDisposable
    {
        public TempDir()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "itu-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string File(string name) => System.IO.Path.Combine(Path, name);

        public string Write(string name, string content)
        {
            string path = File(name);
            System.IO.File.WriteAllText(path, content);
            return path;
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
                // ไฟล์อาจยังถูกเปิดโดย antivirus/indexer — ไม่ทำให้เทสต์ล้ม
            }
        }
    }

    /// <summary>สร้างไฟล์ PDF สำหรับทดสอบ</summary>
    internal static class TestPdfs
    {
        /// <summary>
        /// PDF ที่มี bookmark แม่ชื่อ <paramref name="parent"/> และลูกตาม <paramref name="children"/>
        /// (ชื่อ, จำนวนหน้า) — หน้าแรกเป็นหน้าปก ไม่มี bookmark ลูก
        /// </summary>
        public static string WithBookmarks(string path, string parent, params (string Title, int Pages)[] children)
        {
            using var pdf = new PdfDocument(new PdfWriter(path));
            using var document = new Document(pdf);
            document.Add(new Paragraph("cover"));

            var root = pdf.GetOutlines(false);
            var parentOutline = root.AddOutline(parent);
            parentOutline.AddDestination(PdfExplicitDestination.CreateFit(pdf.GetPage(1)));

            foreach (var (title, pages) in children)
            {
                for (int p = 0; p < pages; p++)
                {
                    document.Add(new AreaBreak(iText.Layout.Properties.AreaBreakType.NEXT_PAGE));
                    document.Add(new Paragraph($"{title} page {p + 1} contract CN-2026-000123 mail user@example.com"));
                    if (p == 0)
                    {
                        var child = parentOutline.AddOutline(title);
                        child.AddDestination(PdfExplicitDestination.CreateFit(pdf.GetPage(pdf.GetNumberOfPages())));
                    }
                }
            }
            return path;
        }

        /// <summary>ตำแหน่งข้อความของ <see cref="WithTextAt"/>: กรอบ --region ที่ครอบค่าพอดี (pt จากมุมบนซ้าย)</summary>
        public const string ValueRegion = "380,80,150,40";

        /// <summary>
        /// PDF ขนาด A4 1 หน้าต่อค่าใน <paramref name="values"/>: ค่าอยู่ใน <see cref="ValueRegion"/> (null = หน้านั้นไม่มีค่า)
        /// ทุกหน้ามีเลขหลอก "999-9-99999-9" นอกกรอบ เพื่อตรวจว่าอ่านเฉพาะในกรอบจริง
        /// </summary>
        public static string WithTextAt(string path, params string?[] values)
        {
            using var pdf = new PdfDocument(new PdfWriter(path));
            using var document = new Document(pdf);
            for (int i = 0; i < values.Length; i++)
            {
                pdf.AddNewPage(iText.Kernel.Geom.PageSize.A4);
                int page = i + 1;
                document.Add(new Paragraph($"body page {page} 999-9-99999-9").SetMargin(0).SetFixedPosition(page, 40, 400, 300));
                if (values[i] is { } value)
                {
                    // A4 สูง 842: bottom 730 → อยู่ในกรอบ top 80..120 (y 722..762)
                    document.Add(new Paragraph(value).SetMargin(0).SetFixedPosition(page, 400, 730, 120));
                }
            }
            return path;
        }

        /// <summary>
        /// เหมือน <see cref="WithTextAt"/> แต่ทุกหน้าวาด Form XObject ตัวเดียวกัน 2 ตัว (แบบไฟล์ statement จริง):
        /// ตัวแรกมีป้าย "ACC" อยู่ในกรอบ ตัวที่สองเป็นพื้นหลังที่ไม่มีข้อความในกรอบ
        /// </summary>
        public static string WithSharedForms(string path, params string?[] values)
        {
            using var pdf = new PdfDocument(new PdfWriter(path));
            var font = iText.Kernel.Font.PdfFontFactory.CreateFont(iText.IO.Font.Constants.StandardFonts.HELVETICA);

            var label = new iText.Kernel.Pdf.Xobject.PdfFormXObject(new iText.Kernel.Geom.Rectangle(0, 0, 595, 842));
            new iText.Kernel.Pdf.Canvas.PdfCanvas(label, pdf).BeginText().SetFontAndSize(font, 10).MoveText(385, 745).ShowText("ACC").EndText();

            var background = new iText.Kernel.Pdf.Xobject.PdfFormXObject(new iText.Kernel.Geom.Rectangle(0, 0, 595, 842));
            var bg = new iText.Kernel.Pdf.Canvas.PdfCanvas(background, pdf);
            bg.Rectangle(20, 20, 555, 802).Stroke();
            bg.BeginText().SetFontAndSize(font, 8).MoveText(40, 40).ShowText("footer outside region").EndText();

            for (int i = 0; i < values.Length; i++)
            {
                var page = pdf.AddNewPage(iText.Kernel.Geom.PageSize.A4);
                var canvas = new iText.Kernel.Pdf.Canvas.PdfCanvas(page);
                canvas.AddXObjectAt(background, 0, 0);
                canvas.AddXObjectAt(label, 0, 0);
                if (values[i] is { } value)
                {
                    canvas.BeginText().SetFontAndSize(font, 10).MoveText(420, 735).ShowText(value).EndText();
                }
            }
            return path;
        }

        /// <summary>
        /// 1-page A4 PDF with Thai lines (Tahoma, Identity-H) at top-left 50,100 and below, one line per item.
        /// Text is written as given, so a broken sara am ("ํา") stays broken when extracted (like real legacy fonts).
        /// </summary>
        public static string WithThaiLines(string path, params string[] lines)
        {
            string fontFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "tahoma.ttf");
            using var pdf = new PdfDocument(new PdfWriter(path));
            var font = iText.Kernel.Font.PdfFontFactory.CreateFont(fontFile, iText.IO.Font.PdfEncodings.IDENTITY_H,
                iText.Kernel.Font.PdfFontFactory.EmbeddingStrategy.PREFER_EMBEDDED);
            var page = pdf.AddNewPage(iText.Kernel.Geom.PageSize.A4);
            var canvas = new iText.Kernel.Pdf.Canvas.PdfCanvas(page);
            for (int i = 0; i < lines.Length; i++)
            {
                canvas.BeginText().SetFontAndSize(font, 14).MoveText(50, 842 - 100 - i * 30).ShowText(lines[i]).EndText();
            }
            return path;
        }

        /// <summary>
        /// A4 PDF with Helvetica 10 pt text placed exactly: baseline at <c>Top</c> points from the top of the page and
        /// the text starting at <c>X</c> (the same top/x that extract --probe-region prints). Pages = highest page used.
        /// </summary>
        public static string WithText(string path, params (int Page, float X, float Top, string Text)[] items)
        {
            using var pdf = new PdfDocument(new PdfWriter(path));
            var font = iText.Kernel.Font.PdfFontFactory.CreateFont(iText.IO.Font.Constants.StandardFonts.HELVETICA);
            int pages = items.Length == 0 ? 1 : items.Max(i => i.Page);
            for (int p = 1; p <= pages; p++)
            {
                var page = pdf.AddNewPage(iText.Kernel.Geom.PageSize.A4);
                var canvas = new iText.Kernel.Pdf.Canvas.PdfCanvas(page);
                foreach (var item in items.Where(i => i.Page == p))
                {
                    canvas.BeginText().SetFontAndSize(font, 10).MoveText(item.X, 842 - item.Top).ShowText(item.Text).EndText();
                }
            }
            return path;
        }

        /// <summary>
        /// 1-page A4 PDF with one Thai line (Tahoma 14 pt, Identity-H), baseline 100 pt from the top, starting at x = 50.
        /// Every part is its own text operation in the given order: a base part is drawn where the previous base ended;
        /// a mark part (vowel above/below, tone) is drawn 0.3 pt past that point — i.e. past the start of the next
        /// consonant, the defect of legacy PDFs that made x-sorting give "โทรศพทั์". A part " " leaves a 10 pt word gap (the subset font reports a 14 pt space).
        /// </summary>
        public static string WithReorderedThai(string path, params string[] parts)
        {
            string fontFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "tahoma.ttf");
            using var pdf = new PdfDocument(new PdfWriter(path));
            var font = iText.Kernel.Font.PdfFontFactory.CreateFont(fontFile, iText.IO.Font.PdfEncodings.IDENTITY_H,
                iText.Kernel.Font.PdfFontFactory.EmbeddingStrategy.PREFER_EMBEDDED);
            var canvas = new iText.Kernel.Pdf.Canvas.PdfCanvas(pdf.AddNewPage(iText.Kernel.Geom.PageSize.A4));
            float x = 50;
            foreach (string part in parts)
            {
                if (part == " ")
                {
                    x += 10;
                    continue;
                }
                bool mark = part.All(c => c == 'ั' || (c >= 'ิ' && c <= 'ฺ') || (c >= '็' && c <= '๎'));
                canvas.BeginText().SetFontAndSize(font, 14).MoveText(mark ? x + 0.3f : x, 842 - 100).ShowText(part).EndText();
                if (!mark) x += font.GetWidth(part, 14);
            }
            return path;
        }

        /// <summary>"โทรศัพท์ ใบเสร็จ" with every mark drawn past the start of the next consonant.</summary>
        public static readonly string[] ReorderedThaiParts = ["โ", "ท", "ร", "ศ", "ั", "พ", "ท", "์", " ", "ใ", "บ", "เ", "ส", "ร", "็", "จ"];

        /// <summary>PDF ธรรมดา n หน้า</summary>
        public static string Simple(string path, int pages = 2) =>
            WithBookmarks(path, "Root", Enumerable.Range(1, pages - 1).Select(i => ($"D{i}", 1)).ToArray());

        public static int PageCount(string path, string? password = null)
        {
            var props = new ReaderProperties();
            if (password != null) props.SetPassword(System.Text.Encoding.UTF8.GetBytes(password));
            using var pdf = new PdfDocument(new PdfReader(path, props));
            return pdf.GetNumberOfPages();
        }
    }

    /// <summary>parse argument ด้วยนิยามคำสั่งจริงใน CommandCatalog</summary>
    internal static class Args
    {
        public static ParsedArgs For(string command, params string[] tokens) =>
            ParsedArgs.Parse(CommandCatalog.Find(command) ?? throw new ArgumentException(command), tokens);
    }
}
