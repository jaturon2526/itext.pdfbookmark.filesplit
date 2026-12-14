using System.Text.Json;
using System.Text.Json.Serialization;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf.Templating
{
    /// <summary>
    /// template.json — อธิบาย template แบบแยกส่วน (วิธี B)
    /// แต่ละ section คือ HTML 1 ไฟล์ แปลงเป็น PDF แยกกัน (มี @page ขนาดกระดาษ/ขอบ/header-footer ของตัวเองได้)
    /// แล้วรวมเป็นไฟล์เดียวตามลำดับใน Sections
    /// </summary>
    public sealed class TemplateManifest
    {
        public const string FileNameDefault = "template.json";

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };

        public string? Name { get; set; }

        /// <summary>ชื่อไฟล์ผลลัพธ์ (Scriban) เช่น "{{ AccountNo }}_{{ Period }}.pdf"</summary>
        public string FileName { get; set; } = "document_{{ _index }}.pdf";

        /// <summary>culture สำหรับจัดรูปแบบตัวเลข/วันที่ใน template เช่น "th-TH", "en-US" (ค่าเริ่มต้น = invariant)</summary>
        public string? Culture { get; set; }

        public DataSettings Data { get; set; } = new();

        public List<SectionSettings> Sections { get; set; } = new();

        /// <summary>ใส่เลขหน้าทั้งเอกสาร (หลังรวมทุก section) — null = ไม่ใส่</summary>
        public PageNumberSettings? PageNumber { get; set; }

        [JsonIgnore]
        public string Folder { get; private set; } = "";

        public static TemplateManifest Load(string templatePath)
        {
            string file = Directory.Exists(templatePath) ? Path.Combine(templatePath, FileNameDefault) : templatePath;
            if (!File.Exists(file))
            {
                throw new FileNotFoundException(Msg.F("Manifest_Missing", FileNameDefault, file), file);
            }

            TemplateManifest manifest;
            try
            {
                manifest = JsonSerializer.Deserialize<TemplateManifest>(File.ReadAllText(file), JsonOptions)
                           ?? throw new InvalidDataException(Msg.Get("Manifest_Empty"));
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException(Msg.F("Manifest_Invalid", ex.Message), ex);
            }

            manifest.Folder = Path.GetDirectoryName(Path.GetFullPath(file))!;
            manifest.Validate();
            return manifest;
        }

        public string ResolvePath(string relativeOrAbsolute) =>
            Path.IsPathRooted(relativeOrAbsolute) ? relativeOrAbsolute : Path.Combine(Folder, relativeOrAbsolute);

        private void Validate()
        {
            NormalizeCollections();

            if (Sections.Count == 0)
            {
                throw new InvalidDataException(Msg.Get("Manifest_NoSections"));
            }

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var section in Sections)
            {
                ValidateSection(section, names);
            }

            if (PageNumber?.Font is { Length: > 0 } font && !File.Exists(ResolvePath(font)))
            {
                throw new InvalidDataException(Msg.F("Manifest_PageFontMissing", ResolvePath(font)));
            }
        }

        /// <summary>System.Text.Json สร้าง Dictionary ใหม่ (แยกตัวพิมพ์) → ห่อใหม่ให้ไม่สนตัวพิมพ์ และเติมค่า null</summary>
        private void NormalizeCollections()
        {
            Data ??= new DataSettings();
            Data.ColumnTypes = new Dictionary<string, string>(Data.ColumnTypes ?? new(), StringComparer.OrdinalIgnoreCase);
            foreach (var paging in Sections.Select(s => s.Paging).OfType<PagingSettings>())
            {
                paging.Opening = new Dictionary<string, string>(paging.Opening ?? new(), StringComparer.OrdinalIgnoreCase);
                paging.SumFields ??= new List<string>();
            }
        }

        private void ValidateSection(SectionSettings s, HashSet<string> names)
        {
            if (string.IsNullOrWhiteSpace(s.File)) throw new InvalidDataException(Msg.F("Manifest_SectionNoFile", s.Name));
            if (string.IsNullOrWhiteSpace(s.Name)) s.Name = Path.GetFileNameWithoutExtension(s.File);
            if (!names.Add(s.Name)) throw new InvalidDataException(Msg.F("Manifest_DuplicateSection", s.Name));
            if (!File.Exists(ResolvePath(s.File))) throw new InvalidDataException(Msg.F("Manifest_SectionFileMissing", s.Name, ResolvePath(s.File)));
            if (s.Paging != null) ValidatePaging(s.Name, s.Paging);
        }

        private static void ValidatePaging(string section, PagingSettings paging)
        {
            if (string.IsNullOrWhiteSpace(paging.Items)) throw new InvalidDataException(Msg.F("Manifest_PagingItems", section));
            if (paging.RowsPerPage < 1) throw new InvalidDataException(Msg.F("Manifest_RowsPerPage", section));
            if (paging.FirstPageRows is < 1) throw new InvalidDataException(Msg.F("Manifest_FirstPageRows", section));
        }
    }

    public sealed class DataSettings
    {
        /// <summary>column ที่ใช้เชื่อม master กับ detail (CSV/Excel) เช่น "AccountNo"</summary>
        public string? Key { get; set; }

        /// <summary>
        /// ชนิดข้อมูลของ column สำหรับ CSV (ค่าใน CSV เป็นข้อความทั้งหมด): decimal, int, date, bool, string
        /// ไม่ระบุ = ข้อความ (กันเลขบัญชีอย่าง 00123 ถูกแปลงเป็น 123)
        /// </summary>
        public Dictionary<string, string> ColumnTypes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class SectionSettings
    {
        public string Name { get; set; } = "";

        /// <summary>ไฟล์ HTML (Scriban template) ของส่วนนี้</summary>
        public string File { get; set; } = "";

        /// <summary>ข้าม section นี้ถ้ารายการชื่อนี้ว่าง/ไม่มี เช่น "transactions"</summary>
        public string? SkipWhenEmpty { get; set; }

        /// <summary>ใส่เลขหน้าของเอกสาร (PageNumber) บนหน้าของ section นี้หรือไม่</summary>
        public bool PageNumber { get; set; } = true;

        /// <summary>แบ่งหน้าเองพร้อมยอดยกมา/ยอดยกไป — null = ให้ pdfHTML ตัดหน้าอัตโนมัติ</summary>
        public PagingSettings? Paging { get; set; }
    }

    /// <summary>
    /// โปรแกรมแบ่งรายการเป็นหน้าให้ก่อน แล้วส่ง pages ให้ template:
    /// pages[i].rows, .number, .count, .is_first, .is_last, .carry_in, .carry_out, .page_total
    /// และทุกแถวได้ _running (ยอดสะสม) ของแต่ละ field ใน SumFields
    /// </summary>
    public sealed class PagingSettings
    {
        /// <summary>ชื่อรายการในข้อมูล เช่น "transactions"</summary>
        public string Items { get; set; } = "";

        public int RowsPerPage { get; set; } = 25;

        /// <summary>จำนวนแถวหน้าแรก (ถ้าหน้าแรกมีหัวเอกสารกินที่) — null = เท่ากับ RowsPerPage</summary>
        public int? FirstPageRows { get; set; }

        /// <summary>field ที่ต้องรวมยอด เช่น ["Amount"]</summary>
        public List<string> SumFields { get; set; } = new();

        /// <summary>ยอดยกมาเริ่มต้นจาก field ของเอกสาร เช่น { "Amount": "OpeningBalance" }</summary>
        public Dictionary<string, string> Opening { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class PageNumberSettings
    {
        /// <summary>{page} = หน้าปัจจุบัน, {pages} = จำนวนหน้าทั้งหมด</summary>
        public string Format { get; set; } = "{page} / {pages}";

        /// <summary>bottom-right, bottom-center, bottom-left, top-right, top-center, top-left</summary>
        public string Position { get; set; } = "bottom-right";

        public float FontSize { get; set; } = 9;

        /// <summary>ระยะจากขอบกระดาษ (pt)</summary>
        public float Margin { get; set; } = 20;

        /// <summary>ไฟล์ฟอนต์ .ttf/.otf (จำเป็นถ้า Format มีภาษาไทย) — null = Helvetica</summary>
        public string? Font { get; set; }
    }
}
