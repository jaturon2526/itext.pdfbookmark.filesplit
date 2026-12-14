using itext.pdfbookmark.filesplit.Pdf;

namespace itext.pdfbookmark.filesplit.Tests
{
    /// <summary>การแบ่งงานของ split: ช่วงหน้าตอนอ่านข้อความ, ขนาดงานย่อย, ต้นฉบับ 1 ชุดต่อ thread และ reader ที่ใช้ซ้ำข้ามหน้า</summary>
    public sealed class SplitPerformanceTests : IDisposable
    {
        private readonly TempDir _dir = new();

        public void Dispose() => _dir.Dispose();

        [Theory]
        [InlineData(100, 16, 200)]        // ไฟล์เล็ก: ไม่ต่ำกว่า 200
        [InlineData(17_498, 16, 273)]     // 17,498 / 64
        [InlineData(1_000_000, 16, 2000)] // ไฟล์ใหญ่มาก: ไม่เกิน 2000
        [InlineData(5_000, 0, 1250)]      // threads ผิด → ใช้ 1
        public void PagesPerRange_ByPagesAndThreads_ReturnsClampedSize(int pages, int threads, int expected)
        {
            Assert.Equal(expected, SplitTextPlanner.PagesPerRange(pages, threads));
        }

        [Theory]
        [InlineData(8_206, 16, 1000, 129)] // เดิม 1000 → 9 ก้อน; ตอนนี้ 64 ก้อน
        [InlineData(10, 16, 1000, 1)]
        [InlineData(1_000_000, 16, 1000, 1000)]
        [InlineData(8_206, 16, 50, 50)]    // ไม่เกิน --chunk-size
        public void WorkUnitSize_ByJobsThreadsAndReopen_ReturnsBalancedSize(int jobs, int threads, int reopenAfter, int expected)
        {
            Assert.Equal(expected, PdfSplitter.WorkUnitSize(jobs, threads, reopenAfter));
        }

        [Theory]
        [InlineData(1, 1)]
        [InlineData(2, 1)]
        [InlineData(4, 2)]
        [InlineData(16, 8)]   // 8 core / 16 thread: fastest in the load test
        [InlineData(32, 8)]   // capped: one file does not scale past 8 threads
        [InlineData(128, 8)]
        public void DefaultThreadsFor_LogicalProcessors_ReturnsHalfCappedAtEight(int logical, int expected)
        {
            Assert.Equal(expected, SplitOptions.DefaultThreadsFor(logical));
        }

        [Fact]
        public void SourceHandle_ReusedAcrossCalls_ReopensOnlyAfterLimit()
        {
            string pdf = TestPdfs.WithTextAt(_dir.File("in.pdf"), "A", "B");

            using var handle = new PdfSplitter.SourceHandle(pdf, reopenAfter: 3);
            var first = handle.Get();
            Assert.Same(first, handle.Get());
            Assert.Same(first, handle.Get());
            Assert.Equal(1, handle.OpenCount);

            Assert.NotSame(first, handle.Get());   // ไฟล์ที่ 4 → เปิดใหม่
            Assert.Equal(2, handle.OpenCount);
            Assert.True(first.IsClosed());

            handle.Reset();                         // หลัง error
            handle.Get();
            Assert.Equal(3, handle.OpenCount);
        }

        [Fact]
        public void RegionTextReader_SharedFormsOnEveryPage_ReusesFormTextWithSameResult()
        {
            string?[] values = ["1112123451", null, "2223456789", "2223456789", "3334567890"];
            string pdf = TestPdfs.WithSharedForms(_dir.File("forms.pdf"), values);
            var region = TextRegion.Parse(TestPdfs.ValueRegion, 1f);

            using var document = PdfDocuments.OpenRead(pdf);
            var reader = new SplitTextPlanner.RegionTextReader();
            for (int page = 1; page <= values.Length; page++)
            {
                var pdfPage = document.GetPage(page);
                var plain = new iText.Kernel.Pdf.Canvas.Parser.Listener.FilteredTextEventListener(
                    new iText.Kernel.Pdf.Canvas.Parser.Listener.LocationTextExtractionStrategy(),
                    new iText.Kernel.Pdf.Canvas.Parser.Filter.TextRegionEventFilter(SplitTextPlanner.ToRectangle(pdfPage, region)));
                string expected = ThaiTextNormalizer.Normalize(iText.Kernel.Pdf.Canvas.Parser.PdfTextExtractor.GetTextFromPage(pdfPage, plain));

                string actual = reader.Read(pdfPage, region);

                Assert.Equal(expected, actual);
                Assert.Contains("ACC", actual);
                if (values[page - 1] is { } value) Assert.Contains(value, actual);
            }
            Assert.Equal(2 * (values.Length - 1), reader.CachedFormHits);   // 2 forms × every page after the first
        }

        [Fact]
        public void ReadValues_SharedForms_ExtractsEveryPageValue()
        {
            string?[] values = ["1112123451", null, "2223456789"];
            string pdf = TestPdfs.WithSharedForms(_dir.File("forms.pdf"), values);
            var settings = new TextSplitSettings(TextRegion.Parse(TestPdfs.ValueRegion, 1f), TextSplitSettings.CompilePattern(@"\d{10}"), "", TextGroupMode.Change);

            var read = SplitTextPlanner.ReadValues(pdf, values.Length, settings, 2, TestContext.Current.CancellationToken);

            Assert.Equal(values, read);
        }

        [Fact]
        public void RegionTextReader_ReusedAcrossPages_MatchesSinglePageRead()
        {
            string?[] values = ["111-2-12345-1", null, "222-3-45678-9", "222-3-45678-9"];
            string pdf = TestPdfs.WithTextAt(_dir.File("in.pdf"), values);
            var region = TextRegion.Parse(TestPdfs.ValueRegion, 1f);

            using var document = PdfDocuments.OpenRead(pdf);
            var reader = new SplitTextPlanner.RegionTextReader();
            for (int page = 1; page <= values.Length; page++)
            {
                string reused = reader.Read(document.GetPage(page), region);
                Assert.Equal(SplitTextPlanner.ReadRegionText(document.GetPage(page), region), reused);
                Assert.Equal(values[page - 1] ?? "", reused.Trim());
            }
        }
    }
}
