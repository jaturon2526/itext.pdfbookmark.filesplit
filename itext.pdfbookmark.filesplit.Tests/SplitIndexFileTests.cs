using System.Diagnostics;
using itext.pdfbookmark.filesplit.Pdf;

namespace itext.pdfbookmark.filesplit.Tests
{
    public sealed class SplitIndexFileTests : IDisposable
    {
        private readonly TempDir _dir = new();
        private static readonly string[] ExpectedSemicolonFiles = { "f1.pdf", "f;2.pdf" };
        private static readonly string[] ExpectedRoundTripFiles = { "one.pdf", "two.pdf" };

        public void Dispose() => _dir.Dispose();

        private SplitPlan Read(string content, int totalPages = 20) =>
            SplitIndexFile.Read(_dir.Write("index.csv", content), totalPages, Stopwatch.StartNew());

        [Fact]
        public void Read_HeaderInAnyColumnOrder()
        {
            var plan = Read("EndPage,Name,StartPage\n3,\"a,1.pdf\",1\n5,b.pdf,4\n");

            Assert.Equal(2, plan.Jobs.Count);
            Assert.Equal("a,1.pdf", plan.Jobs[0].FileName);
            Assert.Equal((1, 3), (plan.Jobs[0].StartPage, plan.Jobs[0].EndPage));
            Assert.Equal((4, 5), (plan.Jobs[1].StartPage, plan.Jobs[1].EndPage));
        }

        [Fact]
        public void Read_NoHeader_SemicolonDelimiter_CommentsAndBlankLinesSkipped()
        {
            var plan = Read("# comment\n\nf1.pdf;1;1\n\"f;2.pdf\";2;3\n");

            Assert.Equal(ExpectedSemicolonFiles, plan.Jobs.Select(j => j.FileName));
        }

        [Fact]
        public void Read_QuotedFieldWithEscapedQuote()
        {
            var plan = Read("\"say \"\"hi\"\"\",1,2\n");
            Assert.EndsWith(".pdf", plan.Jobs[0].FileName);
            Assert.Equal("say \"hi\"", plan.Jobs[0].Title);
        }

        [Fact]
        public void Read_DuplicateNamesAreRenamedInFileOrder()
        {
            var plan = Read("x.pdf,5,6\nx.pdf,1,2\n");

            Assert.Equal(1, plan.RenamedFiles);
            Assert.Equal("x_2.pdf", plan.Jobs.Single(j => j.StartPage == 1).FileName);
            Assert.Equal(1, plan.Jobs[0].StartPage);   // เรียงตามหน้า
        }

        [Fact]
        public void Read_AllErrorsReportedTogether()
        {
            var ex = Assert.Throws<InvalidDataException>(() => Read("ok.pdf,1,2\nbad.pdf,abc,3\nout.pdf,5,999\nshort.pdf,1\n,1,2\n"));

            Assert.Contains("4", ex.Message);
            Assert.Contains("Line 2", ex.Message);
            Assert.Contains("Line 3", ex.Message);
            Assert.Contains("Line 4", ex.Message);
            Assert.Contains("Line 5", ex.Message);
        }

        [Fact]
        public void Read_ManyErrorsAreSummarized()
        {
            string content = string.Concat(Enumerable.Range(1, 30).Select(i => $"f{i}.pdf,x,1\n"));
            var ex = Assert.Throws<InvalidDataException>(() => Read(content));
            Assert.Contains("10", ex.Message);   // "... และอีก 10 บรรทัด"
        }

        [Fact]
        public void Read_MissingFileThrows() =>
            Assert.Throws<FileNotFoundException>(() => SplitIndexFile.Read(_dir.File("nope.csv"), 5, Stopwatch.StartNew()));

        [Fact]
        public void Write_ThenRead_RoundTrips()
        {
            var jobs = new[]
            {
                new SplitJob(1, "Title, \"one\"", "one.pdf", 1, 2),
                new SplitJob(2, "two", "two.pdf", 3, 3),
            };
            string path = _dir.File("sub/out.csv");
            SplitIndexFile.Write(path, jobs);

            var plan = SplitIndexFile.Read(path, 10, Stopwatch.StartNew());
            Assert.Equal(ExpectedRoundTripFiles, plan.Jobs.Select(j => j.FileName));
            Assert.Equal(3, plan.Jobs[1].EndPage);
        }

        [Fact]
        public void Quote_EscapesQuotesAndNewLines() =>
            Assert.Equal("\"a \"\"b\"\" c d\"", SplitIndexFile.Quote("a \"b\" c\nd"));
    }
}
