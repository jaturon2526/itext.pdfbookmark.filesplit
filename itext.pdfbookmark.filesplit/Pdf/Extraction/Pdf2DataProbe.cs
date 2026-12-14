using iText.Pdf2Data;
using Rectangle = iText.Kernel.Geom.Rectangle;

namespace itext.pdfbookmark.filesplit.Pdf.Extraction
{
    /// <summary>
    /// pdf2data --probe --template: recognizes the whole file (pdf2Data 3.x has no page range — cutting pages out
    /// would change the page numbers template rules rely on) and returns every element each field captured.
    /// No JSON/XML is written. Needs a pdf2Data license.
    /// </summary>
    public static class Pdf2DataProbe
    {
        public static List<Pdf2DataProbeItem> Run(string templatePdf, string inputPdf)
        {
            if (!File.Exists(templatePdf))
            {
                throw new FileNotFoundException(Localization.Msg.F("Pdf2Data_TemplateMissing", templatePdf), templatePdf);
            }

            var template = Pdf2DataExtractor.ParseTemplateFromPDF(templatePdf);
            var fields = Pdf2DataResults.Fields(new Pdf2DataExtractor(template).Recognize(inputPdf));

            using var document = PdfDocuments.OpenRead(inputPdf);
            int pageCount = document.GetNumberOfPages();
            return Pdf2DataProbePrinter.ToItems(fields, page => page >= 1 && page <= pageCount ? document.GetPage(page).GetCropBox() : null);
        }
    }
}
