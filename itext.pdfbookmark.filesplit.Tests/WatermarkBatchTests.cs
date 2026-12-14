using itext.pdfbookmark.filesplit.Cli;
using itext.pdfbookmark.filesplit.Commands;
using itext.pdfbookmark.filesplit.Pdf.Watermark;

namespace itext.pdfbookmark.filesplit.Tests
{
    /// <summary>watermark แบบ batch: โฟลเดอร์ย่อย / --file-pattern / ไม่เขียนทับ / ไฟล์เสีย / Ctrl+C</summary>
    public sealed class WatermarkBatchTests : IDisposable
    {
        private readonly TempDir _dir = new();
        private readonly string _input;

        public WatermarkBatchTests()
        {
            _input = _dir.File("in");
            Directory.CreateDirectory(Path.Combine(_input, "sub"));
            TestPdfs.Simple(Path.Combine(_input, "Bill_a.pdf"));
            TestPdfs.Simple(Path.Combine(_input, "Other.pdf"));
            TestPdfs.Simple(Path.Combine(_input, "sub", "Bill_b.pdf"), 3);
        }

        public void Dispose() => _dir.Dispose();

        private static int Run(params string[] tokens) =>
            CommandRunner.Execute(CommandCatalog.Find("watermark")!, Args.For("watermark", tokens));

        private string Out(params string[] parts) => Path.Combine([_dir.File("out"), .. parts]);

        private WatermarkOptions Options(string output, bool recursive = false) => new()
        {
            Input = _input,
            Output = output,
            Text = "T",
            Recursive = recursive,
            MaxDegreeOfParallelism = 2,
        };

        [Fact]
        public void Folder_RecursiveWithPattern_KeepsSubFolders()
        {
            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", Out(), "--recursive", "--file-pattern", "Bill_*.pdf", "--text", "T"));

            Assert.Equal(2, TestPdfs.PageCount(Out("Bill_a.pdf")));
            Assert.Equal(3, TestPdfs.PageCount(Out("sub", "Bill_b.pdf")));
            Assert.False(File.Exists(Out("Other.pdf")));
            Assert.Empty(Directory.GetFiles(Out(), "*" + PdfWatermarker.PartialSuffix, SearchOption.AllDirectories));
        }

        [Fact]
        public void Folder_TopLevelOnlyByDefault()
        {
            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", Out(), "--text", "T"));

            Assert.True(File.Exists(Out("Other.pdf")));
            Assert.False(Directory.Exists(Out("sub")));
        }

        [Fact]
        public void ExistingOutput_SkippedUnlessOverwrite()
        {
            Directory.CreateDirectory(Out());
            File.WriteAllText(Out("Bill_a.pdf"), "older");

            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", Out(), "--text", "T"));
            Assert.Equal("older", File.ReadAllText(Out("Bill_a.pdf")));   // ไม่เขียนทับ
            Assert.True(File.Exists(Out("Other.pdf")));                    // ไฟล์อื่นทำตามปกติ

            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", Out(), "--text", "T", "--overwrite"));
            Assert.Equal(2, TestPdfs.PageCount(Out("Bill_a.pdf")));
        }

        [Fact]
        public void OutputUnderInput_IsNotPickedUpAgain()
        {
            string output = Path.Combine(_input, "done");

            var first = PdfWatermarker.Run(Options(output, recursive: true), TestContext.Current.CancellationToken);
            Assert.Equal(3, first.Succeeded);

            var second = PdfWatermarker.Run(Options(output, recursive: true), TestContext.Current.CancellationToken);
            Assert.Equal(0, second.Succeeded);
            Assert.Equal(3, second.SkippedExisting);   // ไม่หยิบ done\*.pdf มาเป็นต้นฉบับ
            Assert.False(second.Cancelled);
        }

        [Fact]
        public void CorruptFile_ReportedAndNoOutputLeft()
        {
            File.WriteAllText(Path.Combine(_input, "Broken.pdf"), "not a pdf");

            var result = PdfWatermarker.Run(Options(Out()), TestContext.Current.CancellationToken);
            try
            {
                Assert.Equal(2, result.Succeeded);
                var failure = Assert.Single(result.Failures);
                Assert.EndsWith("Broken.pdf", failure.File, StringComparison.Ordinal);
                Assert.Equal("Corrupt", failure.Reason);
                Assert.False(File.Exists(Out("Broken.pdf")));
                Assert.False(File.Exists(Out("Broken.pdf" + PdfWatermarker.PartialSuffix)));

                Assert.NotNull(result.ReportFile);
                Assert.StartsWith("watermark-failed-", Path.GetFileName(result.ReportFile), StringComparison.Ordinal);
                Assert.Contains("Broken.pdf", File.ReadAllText(result.ReportFile!), StringComparison.Ordinal);
            }
            finally
            {
                if (result.ReportFile != null) File.Delete(result.ReportFile);
            }
        }

        [Fact]
        public void Cancelled_BeforeStart_StartsNothing()
        {
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();

            var result = PdfWatermarker.Run(Options(Out(), recursive: true), cancel.Token);

            Assert.True(result.Cancelled);
            Assert.Equal(3, result.NotStarted);
            Assert.Equal(0, result.Succeeded);
            Assert.False(Directory.Exists(Out()));
        }

        [Fact]
        public void SingleFile_FolderOnlyOptionsAreIgnored() =>
            Assert.Equal(ExitCodes.Success, Run("-i", Path.Combine(_input, "Other.pdf"), "-o", Out("one.pdf"), "--recursive", "--text", "T"));

        [Fact]
        public void PatternWithPath_IsInvalid() =>
            Assert.Equal(ExitCodes.InvalidArguments, Run("-i", _input, "-o", Out(), "--file-pattern", "sub\\*.pdf", "--text", "T"));
    }
}
