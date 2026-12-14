using System.Text.RegularExpressions;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf
{
    /// <summary>ไฟล์ PDF ต้นฉบับ 1 ไฟล์ที่พบในโฟลเดอร์ พร้อมโฟลเดอร์ย่อย (relative) ที่ไฟล์นั้นอยู่</summary>
    public sealed record SplitSource(string File, string RelativeFolder);

    /// <summary>
    /// ค้นหาไฟล์ PDF ต้นฉบับจากโฟลเดอร์ (--input-file เป็นโฟลเดอร์):
    /// กรองด้วย wildcard (* และ ?, ไม่สนตัวพิมพ์เล็ก/ใหญ่, หลาย pattern คั่นด้วย ;) และค้นโฟลเดอร์ย่อยเมื่อสั่ง --recursive
    /// </summary>
    public static class SplitInputs
    {
        public const string DefaultPattern = "*.pdf";

        private const string PdfExtension = ".pdf";
        private static readonly char[] PatternSeparators = [';'];
        private static readonly char[] PathSeparators = ['/', '\\'];
        private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

        /// <summary>หาไฟล์ .pdf ที่ชื่อตรงกับ pattern อย่างน้อย 1 อัน เรียงตาม path</summary>
        /// <param name="folder">โฟลเดอร์ต้นทาง</param>
        /// <param name="patterns">wildcard คั่นด้วย ; (null/ว่าง = *.pdf) — จับคู่กับชื่อไฟล์เท่านั้น และต้องเป็นไฟล์ .pdf เสมอ</param>
        /// <param name="recursive">true = ค้นโฟลเดอร์ย่อยทั้งหมด</param>
        /// <param name="excludeFolders">โฟลเดอร์ที่ข้าม (เช่น output / โฟลเดอร์ที่ย้ายต้นฉบับไป ที่อยู่ใต้ input) เพื่อไม่ให้แยกซ้ำ</param>
        /// <exception cref="DirectoryNotFoundException">ไม่พบโฟลเดอร์</exception>
        /// <exception cref="ArgumentException">pattern ไม่ถูกต้อง</exception>
        public static IReadOnlyList<SplitSource> Discover(string folder, string? patterns, bool recursive, IEnumerable<string?>? excludeFolders = null)
        {
            if (!Directory.Exists(folder))
            {
                throw new DirectoryNotFoundException(Msg.F("Inputs_FolderMissing", folder));
            }

            var matchers = ParsePatterns(patterns);
            var excludePrefixes = (excludeFolders ?? []).Select(e => ExcludePrefix(folder, e)).OfType<string>().ToList();
            var enumeration = new EnumerationOptions { RecurseSubdirectories = recursive, IgnoreInaccessible = true };

            return Directory.EnumerateFiles(folder, "*", enumeration)
                .Where(f => IsCandidate(f, matchers) && !excludePrefixes.Exists(prefix => IsUnder(f, prefix)))
                .Order(StringComparer.OrdinalIgnoreCase)
                .Select(f => new SplitSource(f, RelativeFolderOf(folder, f)))
                .ToList();
        }

        /// <summary>แปลง wildcard (* = ตัวอักษรกี่ตัวก็ได้, ? = 1 ตัว) เป็น regex ที่ตรงทั้งชื่อ</summary>
        /// <param name="pattern">wildcard 1 อัน</param>
        public static Regex WildcardToRegex(string pattern)
        {
            string body = Regex.Escape(pattern).Replace("\\*", ".*", StringComparison.Ordinal).Replace("\\?", ".", StringComparison.Ordinal);
            return new Regex("^" + body + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline, MatchTimeout);
        }

        private static List<Regex> ParsePatterns(string? patterns)
        {
            var list = (string.IsNullOrWhiteSpace(patterns) ? DefaultPattern : patterns)
                .Split(PatternSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(p => p.IndexOfAny(PathSeparators) >= 0
                    ? throw new ArgumentException(Msg.F("Inputs_PatternHasPath", p))
                    : WildcardToRegex(p))
                .ToList();

            return list.Count > 0 ? list : throw new ArgumentException(Msg.Get("Inputs_PatternEmpty"));
        }

        private static bool IsCandidate(string file, List<Regex> matchers)
        {
            if (!string.Equals(Path.GetExtension(file), PdfExtension, StringComparison.OrdinalIgnoreCase)) return false;

            string name = Path.GetFileName(file);
            return matchers.Exists(m => m.IsMatch(name));
        }

        /// <summary>
        /// prefix ของโฟลเดอร์ที่ต้องข้าม — เฉพาะเมื่ออยู่ "ใต้" input จริงๆ
        /// (ถ้า output = input ห้ามข้ามทั้งโฟลเดอร์ ไม่งั้นจะไม่เหลือไฟล์ให้แยกเลย)
        /// </summary>
        private static string? ExcludePrefix(string folder, string? excludeFolder)
        {
            if (excludeFolder is null) return null;

            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            string exclude = Path.TrimEndingDirectorySeparator(Path.GetFullPath(excludeFolder));
            return string.Equals(root, exclude, StringComparison.OrdinalIgnoreCase) ? null : exclude + Path.DirectorySeparatorChar;
        }

        private static bool IsUnder(string file, string folderPrefix) =>
            file.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase);

        private static string RelativeFolderOf(string root, string file)
        {
            string relative = Path.GetRelativePath(root, Path.GetDirectoryName(file) ?? root);
            return relative == "." ? "" : relative;
        }
    }
}
