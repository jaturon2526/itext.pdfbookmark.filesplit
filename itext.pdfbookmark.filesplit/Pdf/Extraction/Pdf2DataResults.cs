using iText.Pdf2Data.Result;

namespace itext.pdfbookmark.filesplit.Pdf.Extraction
{
    /// <summary>Converts pdf2Data's ParsingResult into <see cref="Pdf2DataField"/> (shared by JSON output and --probe).</summary>
    internal static class Pdf2DataResults
    {
        public static List<Pdf2DataField> Fields(ParsingResult result)
        {
            var fields = new List<Pdf2DataField>();
            foreach (var (name, groups) in result.GetAllResults().OrderBy(f => f.Key, StringComparer.Ordinal))
            {
                var elements = (groups ?? [])
                    .Where(g => g != null)
                    .SelectMany(g => g)
                    .Where(e => e != null)
                    .Select(ToElement)
                    .ToList();
                fields.Add(new Pdf2DataField(name, result.GetMessage(name), elements));
            }
            return fields;
        }

        private static Pdf2DataElement ToElement(ResultElement element)
        {
            var box = element.GetBbox();
            float x = box?.GetX() ?? 0, y = box?.GetY() ?? 0, width = box?.GetWidth() ?? 0, height = box?.GetHeight() ?? 0;
            int page = element.GetPage();
            return element switch
            {
                ResultTable table => new Pdf2DataElement(page, x, y, width, height, Pdf2DataElement.TableType, null, Rows(table)),
                ResultImage => new Pdf2DataElement(page, x, y, width, height, Pdf2DataElement.ImageType, null, null),
                _ => new Pdf2DataElement(page, x, y, width, height, Pdf2DataElement.TextType, element.ToString() ?? "", null),
            };
        }

        private static List<IReadOnlyList<string>> Rows(ResultTable table)
        {
            var rows = new List<IReadOnlyList<string>>(table.GetNumberOfRows());
            for (int r = 0; r < table.GetNumberOfRows(); r++)
            {
                var cells = new List<string>(table.GetNumberOfColumns());
                for (int c = 0; c < table.GetNumberOfColumns(); c++)
                {
                    cells.Add(table.GetCell(r, c)?.ToString() ?? "");
                }
                rows.Add(cells);
            }
            return rows;
        }
    }
}
