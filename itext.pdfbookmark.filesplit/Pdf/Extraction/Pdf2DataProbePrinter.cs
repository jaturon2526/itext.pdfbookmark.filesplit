using System.Globalization;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf.Extraction
{
    /// <summary>
    /// One recognized element of a template field. Box is in points from the top-left of the page crop box
    /// (same system as split/redact --probe); Page = 0 and no box when the field found nothing.
    /// </summary>
    public sealed record Pdf2DataProbeItem(string Field, int Page, float Left, float Top, float Width, float Height, string RawText, string? Message);

    /// <summary>
    /// Prints pdf2data --probe results: one line per recognized element, value with broken Thai fixed
    /// (<see cref="ThaiTextNormalizer"/>) plus the raw value when it differs — templates match the raw text.
    /// Console only: field values are customer data and must not reach the log.
    /// </summary>
    public static class Pdf2DataProbePrinter
    {
        /// <summary>Longer values (e.g. whole tables) are cut to keep the console readable.</summary>
        public const int MaxValueLength = 200;

        public static void Print(IReadOnlyList<Pdf2DataProbeItem> items, string pageSpec, float unitScale, string unit, TextWriter output)
        {
            ArgumentNullException.ThrowIfNull(items);
            ArgumentNullException.ThrowIfNull(output);
            var pages = PageRange.ParseOrAll(string.IsNullOrWhiteSpace(pageSpec) ? "1" : pageSpec);

            if (items.Count == 0)
            {
                output.WriteLine(Msg.Get("Pdf2Data_ProbeNoFields"));
                return;
            }

            foreach (var field in items.GroupBy(i => i.Field, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var found = field.Where(i => i.Page > 0).ToList();
                if (found.Count == 0)
                {
                    string message = field.Select(i => i.Message).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m)) ?? "";
                    output.WriteLine(Msg.F("Pdf2Data_ProbeNotFound", field.Key, message));
                    continue;
                }

                foreach (var item in found.Where(i => PageRange.Contains(pages, i.Page)).OrderBy(i => i.Page).ThenBy(i => i.Top))
                {
                    string raw = Shorten(item.RawText.ReplaceLineEndings(" ").Trim());
                    string value = ThaiTextNormalizer.Normalize(raw);
                    string box = string.Create(CultureInfo.InvariantCulture,
                        $"{N(item.Left / unitScale)},{N(item.Top / unitScale)},{N(item.Width / unitScale)},{N(item.Height / unitScale)}");
                    output.WriteLine(Msg.F("Pdf2Data_ProbeField", item.Field, item.Page, box, unit, value));
                    if (!string.Equals(value, raw, StringComparison.Ordinal)) output.WriteLine(Msg.F("Pdf2Data_ProbeRaw", raw));
                    if (!string.IsNullOrWhiteSpace(item.Message)) output.WriteLine($"      ! {item.Message}");
                }
            }
        }

        /// <summary>
        /// Fields → printable items: pdf2Data boxes (PDF user space, origin bottom-left) become left/top from the
        /// top-left of the page crop box; a field with no element becomes one "not found" item (Page 0).
        /// </summary>
        public static List<Pdf2DataProbeItem> ToItems(IEnumerable<Pdf2DataField> fields, Func<int, iText.Kernel.Geom.Rectangle?> cropBoxOf)
        {
            ArgumentNullException.ThrowIfNull(fields);
            ArgumentNullException.ThrowIfNull(cropBoxOf);
            var items = new List<Pdf2DataProbeItem>();
            foreach (var field in fields)
            {
                if (field.Elements.Count == 0)
                {
                    items.Add(new Pdf2DataProbeItem(field.Name, 0, 0, 0, 0, 0, "", field.Message));
                    continue;
                }
                foreach (var e in field.Elements)
                {
                    var crop = cropBoxOf(e.Page);
                    float left = crop is null ? e.X : e.X - crop.GetLeft();
                    float top = crop is null ? 0 : crop.GetTop() - (e.Y + e.Height);
                    items.Add(new Pdf2DataProbeItem(field.Name, Math.Max(e.Page, 1), left, top, e.Width, e.Height, e.DisplayText, field.Message));
                }
            }
            return items;
        }

        internal static string Shorten(string text) =>
            text.Length <= MaxValueLength ? text : string.Concat(text.AsSpan(0, MaxValueLength), "…");

        private static string N(float value) => value.ToString("0.#", CultureInfo.InvariantCulture);
    }
}
