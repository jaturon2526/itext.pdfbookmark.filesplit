using System.Globalization;
using iText.Html2pdf;
using iText.Html2pdf.Resolver.Font;
using iText.IO.Font;
using iText.IO.Font.Constants;
using iText.Kernel.Font;
using iText.Kernel.Pdf;
using iText.Kernel.Utils;
using iText.Layout.Element;
using iText.Layout.Properties;
using Scriban;
using Scriban.Runtime;
using LayoutCanvas = iText.Layout.Canvas;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf.Templating
{
    /// <summary>Template ที่ parse แล้ว (ใช้ร่วมกันได้ทุก thread — Scriban Template อ่านอย่างเดียวหลัง parse)</summary>
    internal sealed class CompiledTemplates
    {
        private CompiledTemplates(TemplateManifest manifest, Template fileName, IReadOnlyList<(SectionSettings Section, Template Template)> sections)
        {
            Manifest = manifest;
            FileName = fileName;
            Sections = sections;
            Culture = string.IsNullOrWhiteSpace(manifest.Culture) ? CultureInfo.InvariantCulture : new CultureInfo(manifest.Culture);
        }

        public TemplateManifest Manifest { get; }
        public Template FileName { get; }
        public IReadOnlyList<(SectionSettings Section, Template Template)> Sections { get; }
        public CultureInfo Culture { get; }

        public static CompiledTemplates Compile(TemplateManifest manifest)
        {
            var fileName = Parse(manifest.FileName, "fileName");
            var sections = manifest.Sections
                .Select(s =>
                {
                    string path = manifest.ResolvePath(s.File);
                    return (s, Parse(File.ReadAllText(path), path));
                })
                .ToList();
            return new CompiledTemplates(manifest, fileName, sections);
        }

        private static Template Parse(string text, string source)
        {
            var template = Template.Parse(text, source);
            if (template.HasErrors)
            {
                throw new InvalidDataException(Msg.F("Template_Invalid", source, Environment.NewLine, string.Join(Environment.NewLine, template.Messages)));
            }
            return template;
        }

        /// <summary>render ด้วยข้อมูล 1 record (+ ค่าพิเศษ) — สร้าง TemplateContext ใหม่ทุกครั้ง จึงเรียกพร้อมกันหลาย thread ได้</summary>
        public string Render(Template template, DataRecord record, IDictionary<string, object?>? extra = null)
        {
            var globals = new ScriptObject();
            foreach (var (k, v) in record) globals[k] = v;
            if (extra != null)
            {
                foreach (var (k, v) in extra) globals[k] = v;
            }

            var context = new TemplateContext
            {
                LoopLimit = 0,        // 0 = ไม่จำกัด (ค่าเริ่มต้น 1000 ไม่พอสำหรับ transaction จำนวนมาก)
                LimitToString = 0,    // 0 = ไม่จำกัดขนาดข้อความ (Scriban 7.4 ไม่มี OutputLimit แยก)
                MemberRenamer = member => member.Name,
                StrictVariables = false,
            };
            context.PushCulture(Culture);
            context.PushGlobal(globals);
            return template.Render(context);
        }
    }

    public sealed record DocumentJob(int Index, string FileName, DataRecord Record);

    /// <summary>
    /// สร้างเอกสาร 1 ฉบับ: render แต่ละ section → HTML → PDF (ในหน่วยความจำ) → รวมด้วย PdfMerger → ใส่เลขหน้า
    /// 1 instance ต่อ 1 thread (ConverterProperties/FontProvider ไม่ thread-safe)
    /// </summary>
    internal sealed class DocumentRenderer
    {
        private readonly CompiledTemplates _templates;
        private readonly ConverterProperties _properties;
        private readonly FontProgram? _pageNumberFont;
        private readonly string? _htmlDebugFolder;

        public DocumentRenderer(CompiledTemplates templates, string? fontDirectory, bool useSystemFonts, string? htmlDebugFolder)
        {
            _templates = templates;
            _htmlDebugFolder = htmlDebugFolder;

            var fontProvider = new DefaultFontProvider(true, true, useSystemFonts);
            if (!string.IsNullOrWhiteSpace(fontDirectory)) fontProvider.AddDirectory(fontDirectory);

            // base URI = โฟลเดอร์ template → <link href="style.css">, <img src="logo.png"> อ้างแบบ relative ได้
            _properties = new ConverterProperties()
                .SetFontProvider(fontProvider)
                .SetBaseUri(templates.Manifest.Folder + Path.DirectorySeparatorChar);

            if (templates.Manifest.PageNumber?.Font is { Length: > 0 } font)
            {
                _pageNumberFont = FontProgramFactory.CreateFont(templates.Manifest.ResolvePath(font));
            }
        }

        public void Render(DocumentJob job, string outputPath)
        {
            var parts = new List<(SectionSettings Section, byte[] Pdf)>();
            var extra = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["_index"] = job.Index, ["_file_name"] = job.FileName };

            // grand_total จาก section ที่มี paging (ให้หน้าแรก/ใบเสร็จใช้ยอดรวมได้)
            foreach (var (section, _) in _templates.Sections)
            {
                if (section.Paging != null && section.Paging.SumFields.Count > 0 && !extra.ContainsKey("grand_total"))
                {
                    extra["grand_total"] = PagingBuilder.Build(job.Record, section.Paging).GrandTotal;
                }
            }

            foreach (var (section, template) in _templates.Sections)
            {
                if (section.SkipWhenEmpty is { Length: > 0 } listName
                    && (!job.Record.TryGetValue(listName, out var list) || ValueConverter.IsEmptyList(list)))
                {
                    continue;
                }

                var sectionExtra = new Dictionary<string, object?>(extra, StringComparer.OrdinalIgnoreCase) { ["_section"] = section.Name };
                if (section.Paging != null)
                {
                    var (pages, grandTotal) = PagingBuilder.Build(job.Record, section.Paging);
                    sectionExtra["pages"] = pages;
                    sectionExtra["grand_total"] = grandTotal;
                }

                string html = _templates.Render(template, job.Record, sectionExtra);
                if (_htmlDebugFolder != null)
                {
                    File.WriteAllText(Path.Combine(_htmlDebugFolder, $"{Path.GetFileNameWithoutExtension(job.FileName)}.{section.Name}.html"), html);
                }

                using var buffer = new MemoryStream();
                HtmlConverter.ConvertToPdf(html, buffer, _properties);
                parts.Add((section, buffer.ToArray()));
            }

            if (parts.Count == 0)
            {
                throw new InvalidOperationException(Msg.Get("Template_NoSections"));
            }

            using var output = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024);
            using var target = PdfDocuments.Create(output);
            var merger = new PdfMerger(target);
            var numbered = new List<int>();

            foreach (var (section, pdf) in parts)
            {
                using var source = PdfDocuments.OpenRead(pdf);
                int start = target.GetNumberOfPages() + 1;
                merger.Merge(source, 1, source.GetNumberOfPages());
                if (section.PageNumber)
                {
                    for (int p = start; p <= target.GetNumberOfPages(); p++) numbered.Add(p);
                }
            }

            if (_templates.Manifest.PageNumber is { } pageNumber)
            {
                StampPageNumbers(target, pageNumber, numbered);
            }
        }

        /// <summary>ตำแหน่งแนวนอนของเลขหน้าจาก position (...-left / ...-center / ...-right)</summary>
        private static (float X, TextAlignment Align) HorizontalAnchor(string position, iText.Kernel.Geom.Rectangle size, float margin)
        {
            if (position.EndsWith("left", StringComparison.Ordinal)) return (size.GetLeft() + margin, TextAlignment.LEFT);
            if (position.EndsWith("center", StringComparison.Ordinal)) return (size.GetLeft() + size.GetWidth() / 2, TextAlignment.CENTER);
            return (size.GetRight() - margin, TextAlignment.RIGHT);
        }

        private void StampPageNumbers(PdfDocument document, PageNumberSettings settings, List<int> pages)
        {
            if (pages.Count == 0) return;

            PdfFont font = _pageNumberFont != null
                ? PdfFontFactory.CreateFont(_pageNumberFont, PdfEncodings.IDENTITY_H, PdfFontFactory.EmbeddingStrategy.PREFER_EMBEDDED)
                : PdfFontFactory.CreateFont(StandardFonts.HELVETICA);

            int total = document.GetNumberOfPages();
            string position = settings.Position.ToLowerInvariant();

            foreach (int pageNumber in pages)
            {
                var page = document.GetPage(pageNumber);
                var size = page.GetPageSize();

                float y = position.StartsWith("top", StringComparison.Ordinal) ? size.GetTop() - settings.Margin - settings.FontSize : size.GetBottom() + settings.Margin;
                (float x, TextAlignment align) = HorizontalAnchor(position, size, settings.Margin);

                string text = settings.Format
                    .Replace("{page}", pageNumber.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                    .Replace("{pages}", total.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

                var canvas = new LayoutCanvas(page, size);
                canvas.ShowTextAligned(new Paragraph(text).SetFont(font).SetFontSize(settings.FontSize), x, y, align);
                canvas.Close();
            }
        }
    }
}
