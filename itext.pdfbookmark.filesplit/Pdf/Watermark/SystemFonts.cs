using System.Text.Json;
using iText.IO.Font;
using itext.pdfbookmark.filesplit.Config;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf.Watermark
{
    public sealed record SystemFontInfo(string Family, string FullName, string FontName, string Path);

    /// <summary>
    /// รายชื่อฟอนต์ที่ติดตั้งในเครื่อง (Windows: C:\Windows\Fonts และฟอนต์ที่ติดตั้งเฉพาะผู้ใช้)
    ///
    /// ครั้งแรกจะอ่านชื่อฟอนต์ทุกไฟล์ (FontProgramDescriptor — อ่านเฉพาะตารางชื่อ ไม่โหลด glyph)
    /// แล้วเก็บไว้ที่ %ProgramData%\ITextUtils\font-cache.json ครั้งต่อไปอ่านจากไฟล์นี้ทันที
    /// ติดตั้งฟอนต์ใหม่แล้วให้รัน: fonts --refresh
    /// (ถ้าหาฟอนต์ไม่เจอ หรือไฟล์ฟอนต์ในรายชื่อหายไป จะอ่านใหม่ให้อัตโนมัติ 1 ครั้ง)
    /// </summary>
    public static class SystemFonts
    {
        private const int CacheVersion = 1;
        private static readonly string[] Extensions = [".ttf", ".otf"];
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
        private static readonly object Sync = new();

        private static IReadOnlyList<SystemFontInfo>? _fonts;
        private static bool _scannedThisRun;

        public static string CacheFile => Path.Combine(AppPaths.DataDirectory, "font-cache.json");

        public static DateTime? CacheTime => File.Exists(CacheFile) ? File.GetLastWriteTime(CacheFile) : null;

        public static IReadOnlyList<SystemFontInfo> All
        {
            get
            {
                lock (Sync)
                {
                    return _fonts ??= LoadCache() ?? ScanAndSave();
                }
            }
        }

        /// <summary>อ่านฟอนต์ทั้งหมดในเครื่องใหม่ แล้วบันทึกทับรายชื่อเดิม</summary>
        public static IReadOnlyList<SystemFontInfo> Refresh()
        {
            lock (Sync)
            {
                return _fonts = ScanAndSave();
            }
        }

        public static IEnumerable<string> Folders()
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            if (!string.IsNullOrEmpty(windows)) yield return windows;

            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts");

            // Linux / macOS (เผื่อรันนอก Windows)
            yield return "/usr/share/fonts";
            yield return "/usr/local/share/fonts";
            yield return "/Library/Fonts";
        }

        /// <summary>
        /// หาไฟล์ฟอนต์จากชื่อ เช่น "Tahoma", "TH Sarabun New", "Leelawadee UI"
        /// ลำดับ: ชื่อ family ตรง (เลือกตัว Regular ก่อน) → ชื่อเต็มตรง → ชื่อ PostScript ตรง → ชื่อขึ้นต้นเหมือนกัน
        /// </summary>
        public static SystemFontInfo Find(string name)
        {
            var found = Match(All, name);

            // ไม่เจอ หรือไฟล์ถูกลบไปแล้ว → รายชื่ออาจเก่า อ่านใหม่ 1 ครั้ง
            if ((found == null || !File.Exists(found.Path)) && !_scannedThisRun)
            {
                AppLog.Info(found == null
                    ? Msg.F("Fonts_NotInCache", name)
                    : Msg.F("Fonts_FileGone", found.Path));
                found = Match(Refresh(), name);
            }

            if (found != null && File.Exists(found.Path)) return found;

            string n = name.Trim();
            var similar = All.Where(f => f.Family.Contains(n, StringComparison.OrdinalIgnoreCase) || f.FontName.Contains(n, StringComparison.OrdinalIgnoreCase))
                .Select(f => f.Family).Distinct(StringComparer.OrdinalIgnoreCase).Take(10).ToList();
            throw new ArgumentException(Msg.F("Fonts_NotFound", name) +
                (similar.Count > 0 ? Msg.F("Fonts_Similar", string.Join(", ", similar)) : Msg.Get("Fonts_NotFoundHint")));
        }

        private static SystemFontInfo? Match(IReadOnlyList<SystemFontInfo> fonts, string name)
        {
            string n = name.Trim();

            var family = fonts.Where(f => f.Family.Equals(n, StringComparison.OrdinalIgnoreCase)).ToList();
            if (family.Count > 0)
            {
                return family.FirstOrDefault(IsRegular) ?? family.OrderBy(f => f.FullName.Length).First();
            }

            return fonts.FirstOrDefault(f => f.FullName.Equals(n, StringComparison.OrdinalIgnoreCase))
                   ?? fonts.FirstOrDefault(f => f.FontName.Equals(n, StringComparison.OrdinalIgnoreCase))
                   ?? fonts.Where(f => f.FullName.StartsWith(n, StringComparison.OrdinalIgnoreCase)).OrderBy(f => f.FullName.Length).FirstOrDefault();
        }

        private static bool IsRegular(SystemFontInfo f)
        {
            string full = f.FullName.ToLowerInvariant();
            return full.Equals(f.Family, StringComparison.OrdinalIgnoreCase)
                   || full.EndsWith(" regular", StringComparison.Ordinal)
                   || full.EndsWith(" normal", StringComparison.Ordinal);
        }

        // ------------------------------------------------------------------ cache

        private sealed class CacheData
        {
            public int Version { get; set; }
            public DateTime CreatedAt { get; set; }
            public List<SystemFontInfo> Fonts { get; set; } = new();
        }

        private static List<SystemFontInfo>? LoadCache()
        {
            try
            {
                if (!File.Exists(CacheFile)) return null;
                var data = JsonSerializer.Deserialize<CacheData>(File.ReadAllText(CacheFile), JsonOptions);
                if (data == null || data.Version != CacheVersion || data.Fonts.Count == 0) return null;
                return data.Fonts;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                AppLog.FileOnlyWarn(Msg.F("Fonts_CacheReadFailed", CacheFile, ex.Message));
                return null;
            }
        }

        private static List<SystemFontInfo> ScanAndSave()
        {
            AppLog.Info(Msg.Get("Fonts_Scanning"));
            var fonts = Scan();
            _scannedThisRun = true;

            try
            {
                Directory.CreateDirectory(AppPaths.DataDirectory);
                var data = new CacheData { Version = CacheVersion, CreatedAt = DateTime.Now, Fonts = fonts.ToList() };
                IO.FileUtil.WriteAllTextAtomic(CacheFile, JsonSerializer.Serialize(data, JsonOptions));
                AppLog.Info(Msg.F("Fonts_Saved", fonts.Count, CacheFile));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // เขียน cache ไม่ได้ (เช่น ไม่มีสิทธิ์) ก็ยังใช้งานได้ แค่ต้องอ่านใหม่ทุกครั้ง
                AppLog.Warn(Msg.F("Fonts_SaveFailed", ex.Message));
            }
            return fonts;
        }

        private static List<SystemFontInfo> Scan()
        {
            var list = new List<SystemFontInfo>();
            foreach (string folder in Folders().Where(Directory.Exists))
            {
                List<string> files;
                try
                {
                    files = Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories)
                        .Where(f => Extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                        .ToList();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                foreach (string file in files)
                {
                    try
                    {
                        // อ่านเฉพาะตารางชื่อ — ชื่อ family/full เป็นตัวพิมพ์เล็ก ใช้เทียบแบบไม่สนตัวพิมพ์
                        var d = FontProgramDescriptorFactory.FetchDescriptor(file);
                        if (d == null) continue;
                        list.Add(new SystemFontInfo(d.GetFamilyNameLowerCase() ?? "", d.GetFullNameLowerCase() ?? "", d.GetFontName() ?? "", file));
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        // fault barrier ต่อไฟล์: ฟอนต์ที่เสีย/รูปแบบแปลก (parser โยนได้หลายชนิด) ต้องไม่ทำให้การอ่านฟอนต์อื่นหยุด
                        AppLog.FileOnlyWarn(Msg.F("Fonts_ReadFailed", file, ex.Message));
                    }
                }
            }
            return list.OrderBy(f => f.Family, StringComparer.OrdinalIgnoreCase).ThenBy(f => f.FullName, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
