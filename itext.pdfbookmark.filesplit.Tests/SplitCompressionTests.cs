using iText.Kernel.Pdf;
using itext.pdfbookmark.filesplit.Pdf;
using Xunit;

namespace itext.pdfbookmark.filesplit.Tests
{
    public class SplitCompressionTests
    {
        private static readonly byte[] Content = System.Text.Encoding.ASCII.GetBytes(
            string.Concat(Enumerable.Repeat("q 1 0 0 1 72 720 cm 0 0 m 100 100 l S Q\n", 400)));

        /// <summary>Two-page PDF whose content streams are stored uncompressed and share one large XObject-like stream.</summary>
        private static byte[] UncompressedPdf()
        {
            using var ms = new MemoryStream();
            var props = new WriterProperties().SetCompressionLevel(CompressionConstants.NO_COMPRESSION);
            using (var doc = new PdfDocument(new PdfWriter(ms, props)))
            {
                for (int p = 0; p < 2; p++)
                {
                    var page = doc.AddNewPage();
                    var stream = page.GetFirstContentStream();
                    stream.SetCompressionLevel(CompressionConstants.NO_COMPRESSION);
                    stream.SetData(Content);
                }
            }
            return ms.ToArray();
        }

        private static (byte[] Pdf, int Replaced) Split(byte[] source, bool compress, PdfVersion version)
        {
            using var src = new PdfDocument(new PdfReader(new MemoryStream(source)));
            using var ms = new MemoryStream();
            var props = new WriterProperties().SetPdfVersion(version);
            if (compress) SplitCompression.Apply(props, version);
            int replaced = 0;
            using (var target = new PdfDocument(new PdfWriter(ms, props)))
            {
                src.CopyPagesTo(1, 2, target);
                if (compress) replaced = SplitCompression.RecompressStreams(target);
            }
            return (ms.ToArray(), replaced);
        }

        [Fact]
        public void RecompressStreams_UncompressedContent_SmallerAndDecodesIdentical()
        {
            SplitCompression.ClearCache();
            byte[] source = UncompressedPdf();

            var (plain, _) = Split(source, compress: false, PdfVersion.PDF_1_7);
            var (small, replaced) = Split(source, compress: true, PdfVersion.PDF_1_7);

            Assert.True(replaced >= 2);
            Assert.True(small.Length < source.Length / 4, $"{small.Length} vs source {source.Length}");
            Assert.True(small.Length < plain.Length, $"{small.Length} vs {plain.Length}");
            using var doc = new PdfDocument(new PdfReader(new MemoryStream(small)));
            for (int p = 1; p <= 2; p++)
            {
                Assert.Equal(Content, doc.GetPage(p).GetContentBytes());
                Assert.Equal(PdfName.FlateDecode, doc.GetPage(p).GetFirstContentStream().GetAsName(PdfName.Filter));
            }
        }

        [Fact]
        public void RecompressStreams_SameStreamTwice_SecondUsesCache()
        {
            SplitCompression.ClearCache();
            byte[] source = UncompressedPdf();

            var (first, _) = Split(source, compress: true, PdfVersion.PDF_1_7);
            var (second, _) = Split(source, compress: true, PdfVersion.PDF_1_7);

            Assert.Equal(first.Length, second.Length);
            using var doc = new PdfDocument(new PdfReader(new MemoryStream(second)));
            Assert.Equal(Content, doc.GetPage(2).GetContentBytes());
        }

        [Fact]
        public void Apply_Pdf14_KeepsClassicXref_Pdf17_UsesObjectStreams()
        {
            SplitCompression.ClearCache();
            byte[] source = UncompressedPdf();

            var (v14, _) = Split(source, compress: true, PdfVersion.PDF_1_4);
            var (v17, _) = Split(source, compress: true, PdfVersion.PDF_1_7);

            string text14 = System.Text.Encoding.Latin1.GetString(v14);
            string text17 = System.Text.Encoding.Latin1.GetString(v17);
            Assert.StartsWith("%PDF-1.4", text14);
            Assert.Contains("\nxref", text14);
            Assert.DoesNotContain("/ObjStm", text14);
            Assert.Contains("/ObjStm", text17);
        }

        [Fact]
        public void CanRecompress_OnlyPlainFlateOrUnfiltered()
        {
            using var doc = new PdfDocument(new PdfWriter(new MemoryStream()));
            var plain = (PdfStream)new PdfStream(Content).MakeIndirect(doc);
            var flate = (PdfStream)new PdfStream(Content).MakeIndirect(doc);
            flate.Put(PdfName.Filter, PdfName.FlateDecode);
            var predictor = (PdfStream)new PdfStream(Content).MakeIndirect(doc);
            predictor.Put(PdfName.Filter, PdfName.FlateDecode);
            predictor.Put(PdfName.DecodeParms, new PdfDictionary());
            var jpeg = (PdfStream)new PdfStream(Content).MakeIndirect(doc);
            jpeg.Put(PdfName.Filter, PdfName.DCTDecode);
            var chain = (PdfStream)new PdfStream(Content).MakeIndirect(doc);
            chain.Put(PdfName.Filter, new PdfArray(new List<PdfObject> { PdfName.ASCII85Decode, PdfName.FlateDecode }));

            Assert.True(SplitCompression.CanRecompress(plain));
            Assert.True(SplitCompression.CanRecompress(flate));
            Assert.False(SplitCompression.CanRecompress(predictor));
            Assert.False(SplitCompression.CanRecompress(jpeg));
            Assert.False(SplitCompression.CanRecompress(chain));
            doc.AddNewPage();
        }
    }
}
