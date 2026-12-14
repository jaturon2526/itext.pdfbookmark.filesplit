using itext.pdfbookmark.filesplit.Cli;
using itext.pdfbookmark.filesplit.Commands;
using itext.pdfbookmark.filesplit.Pdf;

namespace itext.pdfbookmark.filesplit.Tests
{
    public sealed class SplitInputsTests : IDisposable
    {
        private readonly TempDir _dir = new();
        private static readonly string[] ExpectedTopLevel = { "Archive_01.pdf", "Bill_01.PDF" };
        private static readonly string[] ExpectedRecursive = { "Archive_01.pdf", "Bill_01.PDF", "deep.pdf", "nested.pdf" };
        private static readonly string[] ExpectedArchiveOnly = { "Archive_01.pdf", "nested.pdf" };

        public SplitInputsTests()
        {
            Touch("Archive_01.pdf");
            Touch("Bill_01.PDF");
            Touch("notes.txt");
            Touch("Archive_02.pdf.bak");
            Touch("sub/nested.pdf");
            Touch("sub/inner/deep.pdf");
        }

        public void Dispose() => _dir.Dispose();

        private void Touch(string relative)
        {
            string path = _dir.File(relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "x");
        }

        private static string[] Names(IEnumerable<SplitSource> sources) =>
            sources.Select(s => Path.GetFileName(s.File)).Order(StringComparer.OrdinalIgnoreCase).ToArray();

        [Fact]
        public void Discover_DefaultIsTopLevelPdfOnly_CaseInsensitive() =>
            Assert.Equal(ExpectedTopLevel, Names(SplitInputs.Discover(_dir.Path, null, recursive: false)));

        [Fact]
        public void Discover_RecursiveKeepsRelativeFolders()
        {
            var sources = SplitInputs.Discover(_dir.Path, "", recursive: true);

            Assert.Equal(ExpectedRecursive, Names(sources));
            Assert.Equal("", sources.Single(s => s.File.EndsWith("Archive_01.pdf", StringComparison.Ordinal)).RelativeFolder);
            Assert.Equal("sub", sources.Single(s => s.File.EndsWith("nested.pdf", StringComparison.Ordinal)).RelativeFolder);
            Assert.Equal(Path.Combine("sub", "inner"), sources.Single(s => s.File.EndsWith("deep.pdf", StringComparison.Ordinal)).RelativeFolder);
        }

        [Fact]
        public void Discover_WildcardsAreCaseInsensitiveAndCombinable()
        {
            Assert.Equal("Archive_01.pdf", Assert.Single(Names(SplitInputs.Discover(_dir.Path, "archive_*.PDF", recursive: false))));
            Assert.Equal("Bill_01.PDF", Assert.Single(Names(SplitInputs.Discover(_dir.Path, "Bill_0?.pdf", recursive: false))));
            Assert.Equal(ExpectedTopLevel, Names(SplitInputs.Discover(_dir.Path, "Archive_*; Bill_* ;", recursive: false)));
            Assert.Equal(ExpectedArchiveOnly, Names(SplitInputs.Discover(_dir.Path, "Archive_*.pdf;nested.pdf", recursive: true)));
        }

        [Fact]
        public void Discover_PatternOnlyMatchesPdfFiles() =>
            Assert.Empty(SplitInputs.Discover(_dir.Path, "*.txt", recursive: true));

        [Fact]
        public void Discover_SpecialCharactersAreLiteral() =>
            Assert.Empty(SplitInputs.Discover(_dir.Path, "Archive_(01).pdf", recursive: false));

        [Fact]
        public void Discover_SkipsExcludedFolder()
        {
            var sources = SplitInputs.Discover(_dir.Path, null, recursive: true, excludeFolders: [_dir.File("sub")]);
            Assert.Equal(ExpectedTopLevel, Names(sources));
        }

        [Fact]
        public void Discover_ExcludeFolderEqualToInputIsIgnored() =>
            Assert.Equal(ExpectedTopLevel, Names(SplitInputs.Discover(_dir.Path, null, recursive: false, excludeFolders: [_dir.Path + Path.DirectorySeparatorChar])));

        [Theory]
        [InlineData("sub/*.pdf")]
        [InlineData("sub\\*.pdf")]
        [InlineData(" ; ")]
        public void Discover_InvalidPatternThrows(string pattern) =>
            Assert.Throws<ArgumentException>(() => SplitInputs.Discover(_dir.Path, pattern, recursive: false));

        [Fact]
        public void Discover_MissingFolderThrows() =>
            Assert.Throws<DirectoryNotFoundException>(() => SplitInputs.Discover(_dir.File("nope"), null, recursive: false));
    }

    public class SplitPdfVersionsTests
    {
        [Theory]
        [InlineData(null, "1.7")]
        [InlineData("", "1.7")]
        [InlineData("1.4", "1.4")]
        [InlineData(" 1.5 ", "1.5")]
        [InlineData("1.6", "1.6")]
        [InlineData("1.7", "1.7")]
        [InlineData("2.0", "2.0")]
        [InlineData("2", "2.0")]
        public void Parse_AcceptsSupportedValues(string? text, string expectedLabel) =>
            Assert.Equal(expectedLabel, SplitPdfVersions.Label(SplitPdfVersions.Parse(text)));

        [Theory]
        [InlineData("1.3")]
        [InlineData("1.8")]
        [InlineData("3.0")]
        [InlineData("abc")]
        public void Parse_UnsupportedThrowsWithSupportedList(string text)
        {
            var ex = Assert.Throws<ArgumentException>(() => SplitPdfVersions.Parse(text));
            Assert.Contains(SplitPdfVersions.SupportedList, ex.Message);
        }

        [Theory]
        [InlineData("%PDF-1.7\n%âã", 1, 7)]
        [InlineData("junk\r\n%PDF-2.0\n", 2, 0)]
        [InlineData("%PDF-1.4", 1, 4)]
        public void ParseHeader_ReadsVersion(string head, int major, int minor) =>
            Assert.Equal(new Version(major, minor), SplitPdfVersions.ParseHeader(head));

        [Theory]
        [InlineData("not a pdf")]
        [InlineData("%PDF-x.y")]
        [InlineData("")]
        public void ParseHeader_InvalidReturnsNull(string head) => Assert.Null(SplitPdfVersions.ParseHeader(head));

        [Fact]
        public void IsSourceNewer_ComparesAgainstTarget()
        {
            var target = SplitPdfVersions.Parse("1.5");
            Assert.True(SplitPdfVersions.IsSourceNewer(new Version(1, 7), target));
            Assert.False(SplitPdfVersions.IsSourceNewer(new Version(1, 5), target));
            Assert.False(SplitPdfVersions.IsSourceNewer(new Version(1, 3), target));
            Assert.False(SplitPdfVersions.IsSourceNewer(null, target));
        }

        [Fact]
        public void ReadHeaderVersion_MissingFileReturnsNull() =>
            Assert.Null(SplitPdfVersions.ReadHeaderVersion(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".pdf")));
    }

    /// <summary>split แบบโฟลเดอร์ (--input-file เป็นโฟลเดอร์ + --file-pattern + --recursive) และ --pdf-version แบบ end-to-end</summary>
    public sealed class SplitFolderCommandTests : IDisposable
    {
        private readonly TempDir _dir = new();
        private readonly string _input;
        private static readonly string[] ExpectedOutputFolders = { "Archive_a", "Bill_b", "sub" };
        private static readonly string[] ExpectedFlatFiles = { "A001.pdf", "A001_2.pdf", "A001_3.pdf", "A002.pdf" };

        public SplitFolderCommandTests()
        {
            _input = Directory.CreateDirectory(_dir.File("in")).FullName;
            TestPdfs.WithBookmarks(Path.Combine(_input, "Archive_a.pdf"), "ArchiveFilename", ("A001", 2), ("A002", 1));
            TestPdfs.WithBookmarks(Path.Combine(_input, "Bill_b.pdf"), "ArchiveFilename", ("A001", 1));
            Directory.CreateDirectory(Path.Combine(_input, "sub"));
            TestPdfs.WithBookmarks(Path.Combine(_input, "sub", "Archive_c.pdf"), "ArchiveFilename", ("A001", 3));
        }

        public void Dispose() => _dir.Dispose();

        private static int Run(params string[] tokens) =>
            CommandRunner.Execute(CommandCatalog.Find("split")!, Args.For("split", tokens));

        private string Out(params string[] parts) => Path.Combine([_dir.File("out"), .. parts]);

        [Fact]
        public void Folder_SplitsEveryTopLevelPdfIntoItsOwnSubfolder()
        {
            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", _dir.File("out"), "--threads", "2"));

            Assert.Equal(2, TestPdfs.PageCount(Out("Archive_a", "A001.pdf")));
            Assert.True(File.Exists(Out("Archive_a", "A002.pdf")));
            Assert.True(File.Exists(Out("Bill_b", "A001.pdf")));
            Assert.False(Directory.Exists(Out("sub")));   // ไม่ได้สั่ง --recursive
        }

        [Fact]
        public void Folder_PatternFiltersFiles()
        {
            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", _dir.File("out"), "--file-pattern", "Archive_*.pdf"));

            Assert.True(Directory.Exists(Out("Archive_a")));
            Assert.False(Directory.Exists(Out("Bill_b")));
        }

        [Fact]
        public void Folder_RecursiveMirrorsSubfolders()
        {
            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", _dir.File("out"), "--recursive", "--file-pattern", "Archive_*"));

            Assert.True(File.Exists(Out("Archive_a", "A001.pdf")));
            Assert.Equal("A001.pdf", Path.GetFileName(Assert.Single(Directory.GetFiles(Out("sub", "Archive_c")))));
            Assert.False(Directory.Exists(Out("Bill_b")));
        }

        [Fact]
        public void Folder_OutputInsideInputIsNotSplitAgain()
        {
            string output = Path.Combine(_input, "out");
            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", output, "-r"));
            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", output, "-r"));   // รอบสอง: ไม่หยิบ PDF ในโฟลเดอร์ output มาแยกซ้ำ

            var created = Directory.GetDirectories(output).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();
            Assert.Equal(ExpectedOutputFolders, created);
        }

        [Fact]
        public void Folder_OutputSameAsInput_SplitsAndSkipsPreviousOutputsOnRerun()
        {
            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", _input, "-r", "--file-pattern", "Archive_*.pdf"));
            Assert.True(File.Exists(Path.Combine(_input, "Archive_a", "A001.pdf")));
            Assert.True(File.Exists(Path.Combine(_input, "sub", "Archive_c", "A001.pdf")));

            // รอบสอง ใช้ *.pdf: ไฟล์ผลลัพธ์ (ไม่มี bookmark) ต้องไม่ถูกหยิบมาแยก ไม่งั้น exit code จะเป็น Error
            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", _input, "-r"));
            Assert.False(Directory.Exists(Path.Combine(_input, "Archive_a", "A001")));
        }

        [Fact]
        public void ExcludePreviousOutputs_DropsFilesInsideOtherSourcesOutputFolder()
        {
            var sources = new[]
            {
                new SplitSource(Path.Combine(_input, "Archive_a.pdf"), ""),
                new SplitSource(Path.Combine(_input, "Archive_a", "A001.pdf"), "Archive_a"),
                new SplitSource(Path.Combine(_input, "sub", "Archive_c.pdf"), "sub"),
                new SplitSource(Path.Combine(_input, "sub", "Archive_c", "A001.pdf"), Path.Combine("sub", "Archive_c")),
                new SplitSource(Path.Combine(_input, "other", "x.pdf"), "other"),
            };

            var kept = SplitBatch.ExcludePreviousOutputs(sources, _input).Select(s => s.File).ToArray();

            Assert.Equal(3, kept.Length);
            Assert.DoesNotContain(kept, f => f.EndsWith("A001.pdf", StringComparison.Ordinal));
        }

        [Fact]
        public void Flat_PutsEverySourceIntoOneFolderAndRenamesCrossFileDuplicates()
        {
            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", _dir.File("out"), "-r", "--flat"));
            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", _dir.File("out"), "-r", "--flat"));   // รันซ้ำ: ชื่อเดิม เขียนทับ ไม่งอก _4

            var files = Directory.GetFiles(Out()).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();
            Assert.Equal(ExpectedFlatFiles, files);
            Assert.Empty(Directory.GetDirectories(Out()));
            Assert.Equal(2, TestPdfs.PageCount(Out("A001.pdf")));     // Archive_a (ต้นฉบับแรกตามลำดับ path)
            Assert.Equal(1, TestPdfs.PageCount(Out("A001_2.pdf")));   // Bill_b
            Assert.Equal(3, TestPdfs.PageCount(Out("A001_3.pdf")));   // sub\Archive_c
        }

        [Fact]
        public void Flat_RequiresOutputDifferentFromInput()
        {
            Assert.Equal(ExitCodes.InvalidArguments, Run("-i", _input, "-o", _input, "--flat"));
            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", Path.Combine(_input, "flat-out"), "-r", "--flat"));
            Assert.True(File.Exists(Path.Combine(_input, "flat-out", "A001_3.pdf")));
        }

        [Fact]
        public void Folder_DryRunCreatesNothing()
        {
            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", _dir.File("out"), "--dry-run", "-r"));
            Assert.False(Directory.Exists(_dir.File("out")));
        }

        [Fact]
        public void Folder_FileWithoutBookmarkMakesExitCodeErrorButOthersAreStillSplit()
        {
            TestPdfs.WithBookmarks(Path.Combine(_input, "Archive_nobm.pdf"), "OtherParent", ("X", 1));

            Assert.Equal(ExitCodes.Error, Run("-i", _input, "-o", _dir.File("out"), "--file-pattern", "Archive_*.pdf"));
            Assert.True(File.Exists(Out("Archive_a", "A001.pdf")));
        }

        [Fact]
        public void Folder_CorruptPdfDoesNotStopOthers()
        {
            File.WriteAllText(Path.Combine(_input, "Archive_broken.pdf"), "not a pdf");

            Assert.Equal(ExitCodes.Error, Run("-i", _input, "-o", _dir.File("out"), "--file-pattern", "Archive_*.pdf"));
            Assert.True(File.Exists(Out("Archive_a", "A001.pdf")));
        }

        [Fact]
        public void Folder_NoMatchingFilesIsInvalidArguments()
        {
            Assert.Equal(ExitCodes.InvalidArguments, Run("-i", _input, "-o", _dir.File("out"), "--file-pattern", "Nope_*.pdf"));
            Assert.Equal(ExitCodes.InvalidArguments, Run("-i", _input, "-o", _dir.File("out"), "--file-pattern", "Archive_c.pdf"));   // อยู่ใน sub เท่านั้น ต้องใช้ --recursive
        }

        [Fact]
        public void Folder_RejectsIndexFileOptions()
        {
            string index = _dir.Write("idx.csv", "x.pdf,1,1\n");
            Assert.Equal(ExitCodes.InvalidArguments, Run("-i", _input, "-o", _dir.File("out"), "--index-file", index));
            Assert.Equal(ExitCodes.InvalidArguments, Run("-i", _input, "-o", _dir.File("out"), "--export-index", _dir.File("e.csv")));
            Assert.Equal(ExitCodes.InvalidArguments, Run("-i", _input, "-o", _dir.File("out"), "--export-index", index));   // existing file
            Assert.False(Directory.Exists(Out()));
        }

        [Fact]
        public void ExportIndex_Folder_WritesOneIndexPerSourceMirroringSubfolders()
        {
            string indexRoot = _dir.File("index");

            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", _dir.File("out"), "-r", "--export-index", indexRoot, "--threads", "2"));

            Assert.Equal(
                ["FileName,StartPage,EndPage,Title", "\"A001.pdf\",2,3,\"A001\"", "\"A002.pdf\",4,4,\"A002\""],
                File.ReadAllLines(Path.Combine(indexRoot, "Archive_a.csv")));
            Assert.Equal(2, File.ReadAllLines(Path.Combine(indexRoot, "Bill_b.csv")).Length);
            Assert.Equal(2, File.ReadAllLines(Path.Combine(indexRoot, "sub", "Archive_c.csv")).Length);
            Assert.True(File.Exists(Out("Archive_a", "A002.pdf")));
            Assert.True(File.Exists(Out("sub", "Archive_c", "A001.pdf")));
        }

        [Fact]
        public void ExportIndex_FolderDryRun_WritesIndexesWithoutPdfs()
        {
            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", _dir.File("out"), "--export-index", _dir.File("out"), "--dry-run"));

            Assert.True(File.Exists(Out("Archive_a.csv")));
            Assert.True(File.Exists(Out("Bill_b.csv")));
            Assert.False(File.Exists(Out("Archive_a", "A001.pdf")));
        }

        [Fact]
        public void PdfVersion_WritesRequestedHeader_DefaultIs17()
        {
            string single = Path.Combine(_input, "Bill_b.pdf");

            Assert.Equal(ExitCodes.Success, Run("-i", single, "-o", _dir.File("v14"), "--pdf-version", "1.4"));
            Assert.Equal(new Version(1, 4), SplitPdfVersions.ReadHeaderVersion(Path.Combine(_dir.File("v14"), "A001.pdf")));

            Assert.Equal(ExitCodes.Success, Run("-i", single, "-o", _dir.File("v20"), "--pdf-version", "2.0"));
            Assert.Equal(new Version(2, 0), SplitPdfVersions.ReadHeaderVersion(Path.Combine(_dir.File("v20"), "A001.pdf")));

            Assert.Equal(ExitCodes.Success, Run("-i", single, "-o", _dir.File("vdef")));
            Assert.Equal(new Version(1, 7), SplitPdfVersions.ReadHeaderVersion(Path.Combine(_dir.File("vdef"), "A001.pdf")));
        }

        [Fact]
        public void PdfVersion_AppliesToFolderMode()
        {
            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", _dir.File("out"), "--pdf-version", "1.5"));
            Assert.Equal(new Version(1, 5), SplitPdfVersions.ReadHeaderVersion(Out("Bill_b", "A001.pdf")));
        }

        [Fact]
        public void Compress_FolderMode_SameFilesNoLargerAndReadable()
        {
            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", _dir.File("plain"), "-r"));
            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", _dir.File("small"), "-r", "--compress"));

            var plain = Directory.GetFiles(_dir.File("plain"), "*.pdf", SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(_dir.File("plain"), p)).Order().ToArray();
            var small = Directory.GetFiles(_dir.File("small"), "*.pdf", SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(_dir.File("small"), p)).Order().ToArray();
            Assert.Equal(plain, small);
            foreach (string rel in small)
            {
                string a = Path.Combine(_dir.File("plain"), rel), b = Path.Combine(_dir.File("small"), rel);
                Assert.True(new FileInfo(b).Length <= new FileInfo(a).Length, rel);
                using var pa = new iText.Kernel.Pdf.PdfDocument(new iText.Kernel.Pdf.PdfReader(a));
                using var pb = new iText.Kernel.Pdf.PdfDocument(new iText.Kernel.Pdf.PdfReader(b));
                Assert.Equal(pa.GetNumberOfPages(), pb.GetNumberOfPages());
                for (int p = 1; p <= pa.GetNumberOfPages(); p++)
                {
                    Assert.Equal(pa.GetPage(p).GetContentBytes(), pb.GetPage(p).GetContentBytes());
                }
            }
        }

        [Fact]
        public void PathSwallowingFollowingOptions_IsInvalidArguments()
        {
            // cmd: -o "D:\out\" -r  →  Windows ให้ค่า -o = D:\out" -r (\" เป็นตัวอักษร)
            string swallowed = _dir.File("out") + "\" -r --flat";
            Assert.Equal(ExitCodes.InvalidArguments, Run("-i", _input, "-o", swallowed));
            Assert.False(Directory.Exists(_dir.File("out")));
        }

        [Fact]
        public void MoveSource_MovesOnlyCompletelySplitSourcesAndMirrorsSubfolders()
        {
            TestPdfs.WithBookmarks(Path.Combine(_input, "Archive_nobm.pdf"), "OtherParent", ("X", 1));
            string done = _dir.File("done");

            Assert.Equal(ExitCodes.Error, Run("-i", _input, "-o", _dir.File("out"), "-r", "--file-pattern", "Archive_*.pdf", "--move-source-to", done));

            Assert.True(File.Exists(Path.Combine(done, "Archive_a.pdf")));
            Assert.True(File.Exists(Path.Combine(done, "sub", "Archive_c.pdf")));       // คงโครงโฟลเดอร์ย่อย
            Assert.False(File.Exists(Path.Combine(_input, "Archive_a.pdf")));
            Assert.True(File.Exists(Path.Combine(_input, "Archive_nobm.pdf")));          // ไม่มี bookmark → ไม่ย้าย
            Assert.True(File.Exists(Path.Combine(_input, "Bill_b.pdf")));                // ไม่ตรง pattern → ไม่แตะ
            Assert.True(File.Exists(Out("Archive_a", "A001.pdf")));
        }

        [Fact]
        public void MoveSource_UnderInputIsNotRediscovered()
        {
            string done = Path.Combine(_input, "done");
            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", _dir.File("out"), "-r", "--move-source-to", done));
            Assert.Equal(ExitCodes.InvalidArguments, Run("-i", _input, "-o", _dir.File("out"), "-r", "--move-source-to", done));   // เหลือแต่ไฟล์ใน done → ไม่พบไฟล์ใหม่
            Assert.True(File.Exists(Path.Combine(done, "Bill_b.pdf")));
        }

        [Fact]
        public void MoveSource_SingleFile_RenamesWhenTargetExists()
        {
            string done = Directory.CreateDirectory(_dir.File("done")).FullName;
            File.WriteAllText(Path.Combine(done, "Bill_b.pdf"), "older");

            Assert.Equal(ExitCodes.Success, Run("-i", Path.Combine(_input, "Bill_b.pdf"), "-o", _dir.File("out"), "--move-source-to", done));

            Assert.Equal("older", File.ReadAllText(Path.Combine(done, "Bill_b.pdf")));   // ไม่เขียนทับของเดิม
            Assert.True(File.Exists(Path.Combine(done, "Bill_b_2.pdf")));
        }

        [Fact]
        public void DisposalOptions_Validation()
        {
            string bill = Path.Combine(_input, "Bill_b.pdf");
            Assert.Equal(ExitCodes.InvalidArguments, Run("-i", bill, "-o", _dir.File("o"), "--delete-source", "--move-source-to", _dir.File("done")));
            Assert.Equal(ExitCodes.InvalidArguments, Run("-i", bill, "-o", _dir.File("o"), "--move-source-to", _input));   // โฟลเดอร์เดียวกับต้นฉบับ
            Assert.Equal(ExitCodes.InvalidArguments, Run("-i", _input, "-o", _dir.File("o"), "--move-source-to", _input));
            Assert.True(File.Exists(bill));
        }

        [Fact]
        public void DryRun_NeverDeletesOrMovesSources()
        {
            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", _dir.File("out"), "-r", "--dry-run", "--delete-source"));
            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-o", _dir.File("out"), "-r", "--dry-run", "--move-source-to", _dir.File("done")));

            Assert.True(File.Exists(Path.Combine(_input, "Bill_b.pdf")));
            Assert.False(Directory.Exists(_dir.File("done")));
        }

        [Fact]
        public void DeleteSource_FailedSplitKeepsSource()
        {
            string broken = Path.Combine(_input, "Archive_broken.pdf");
            File.WriteAllText(broken, "not a pdf");

            Assert.Equal(ExitCodes.Error, Run("-i", broken, "-o", _dir.File("out"), "--delete-source"));
            Assert.True(File.Exists(broken));
        }

        [Fact]
        public void NoOutput_SingleFile_WritesNextToSourceWithoutOverwriting()
        {
            string single = Path.Combine(_input, "Bill_b.pdf");
            File.WriteAllText(Path.Combine(_input, "A001.pdf"), "existing");   // ไฟล์เดิมในโฟลเดอร์ต้องไม่ถูกทับ

            Assert.Equal(ExitCodes.Success, Run("-i", single));

            Assert.Equal("existing", File.ReadAllText(Path.Combine(_input, "A001.pdf")));
            Assert.Equal(1, TestPdfs.PageCount(Path.Combine(_input, "A001_2.pdf")));
            Assert.True(File.Exists(single));                                  // ไม่ได้สั่งลบ/ย้าย
        }

        [Fact]
        public void NoOutput_BookmarkNamedLikeSourceDoesNotOverwriteSource()
        {
            string source = TestPdfs.WithBookmarks(_dir.File("Same.pdf"), "ArchiveFilename", ("Same", 2));

            Assert.Equal(ExitCodes.Success, Run("-i", source));

            Assert.True(TestPdfs.PageCount(source) > 2);                       // ต้นฉบับ (มีหน้าปก) ยังอยู่ครบ
            Assert.Equal(2, TestPdfs.PageCount(_dir.File("Same_2.pdf")));
        }

        [Fact]
        public void NoOutput_Folder_WritesNextToEachSourceAndMovesSources()
        {
            string done = _dir.File("done");

            Assert.Equal(ExitCodes.Success, Run("-i", _input, "-r", "--move-source-to", done));

            Assert.Equal(2, TestPdfs.PageCount(Path.Combine(_input, "A001.pdf")));      // Archive_a (ต้นฉบับแรกในโฟลเดอร์)
            Assert.True(File.Exists(Path.Combine(_input, "A002.pdf")));
            Assert.Equal(1, TestPdfs.PageCount(Path.Combine(_input, "A001_2.pdf")));    // Bill_b ชื่อซ้ำในโฟลเดอร์เดียวกัน
            Assert.Equal(3, TestPdfs.PageCount(Path.Combine(_input, "sub", "A001.pdf"))); // คนละโฟลเดอร์ ไม่ต้องเปลี่ยนชื่อ
            Assert.False(File.Exists(Path.Combine(_input, "Archive_a.pdf")));
            Assert.True(File.Exists(Path.Combine(done, "sub", "Archive_c.pdf")));
        }

        [Fact]
        public void NoOutput_Folder_RequiresMoveOrDeleteUnlessDryRun()
        {
            Assert.Equal(ExitCodes.InvalidArguments, Run("-i", _input));
            Assert.Equal(ExitCodes.InvalidArguments, Run("-i", _input, "--flat", "--move-source-to", _dir.File("done")));
            Assert.Equal(ExitCodes.Success, Run("-i", _input, "--dry-run"));
            Assert.False(File.Exists(Path.Combine(_input, "A001.pdf")));
        }

        [Fact]
        public void PdfVersion_UnsupportedIsInvalidArguments() =>
            Assert.Equal(ExitCodes.InvalidArguments, Run("-i", Path.Combine(_input, "Bill_b.pdf"), "-o", _dir.File("o"), "--pdf-version", "1.3"));

        [Fact]
        public void SingleFile_StillIgnoresFolderOnlyOptionsWithWarning() =>
            Assert.Equal(ExitCodes.Success, Run("-i", Path.Combine(_input, "Bill_b.pdf"), "-o", _dir.File("o"), "--recursive", "--file-pattern", "x"));
    }

    public sealed class SplitSkipReportTests : IDisposable
    {
        private readonly TempDir _dir = new();

        public void Dispose() => _dir.Dispose();

        private static SplitPlan Plan(int jobs) =>
            new(10, jobs, Enumerable.Range(1, jobs).Select(i => new SplitJob(i, $"J{i}", $"J{i}.pdf", i, i)).ToList(), 0, 0, TimeSpan.Zero);

        private static SplitFileResult FileResult(string name, SplitResult? result, string? error = null, SplitSkipReason? reason = null) =>
            new(new SplitSource(Path.Combine("D:", "in", name), name.StartsWith("sub", StringComparison.Ordinal) ? "sub" : ""), "out", result, error, reason);

        private static SplitResult Ok(int jobs) => new(Plan(jobs), jobs, [], false, TimeSpan.Zero, null);

        [Fact]
        public void Classify_GroupsExceptions()
        {
            Assert.Equal(SplitSkipReason.Password, SplitSkipReport.Classify(new iText.Kernel.Exceptions.BadPasswordException("x")));
            Assert.Equal(SplitSkipReason.Access, SplitSkipReport.Classify(new IOException("locked")));
            Assert.Equal(SplitSkipReason.Access, SplitSkipReport.Classify(new UnauthorizedAccessException("denied")));
            Assert.Equal(SplitSkipReason.Access, SplitSkipReport.Classify(new FileNotFoundException("gone")));
            Assert.Equal(SplitSkipReason.Corrupt, SplitSkipReport.Classify(new iText.Kernel.Exceptions.PdfException("Trailer not found")));
            Assert.Equal(SplitSkipReason.Corrupt, SplitSkipReport.Classify(new InvalidOperationException("bad")));
        }

        [Fact]
        public void ReasonOf_AndDescribe()
        {
            var partial = new SplitResult(Plan(3), 2, [new SplitFailure(Plan(3).Jobs[0], "boom")], false, TimeSpan.Zero, "fail.csv");

            Assert.Null(SplitSkipReport.ReasonOf(FileResult("ok.pdf", Ok(2))));
            Assert.Equal(SplitSkipReason.NoBookmark, SplitSkipReport.ReasonOf(FileResult("nobm.pdf", Ok(0))));
            Assert.Equal(SplitSkipReason.PartialFailure, SplitSkipReport.ReasonOf(FileResult("part.pdf", partial)));
            Assert.Equal(SplitSkipReason.Password, SplitSkipReport.ReasonOf(FileResult("pw.pdf", null, "bad password", SplitSkipReason.Password)));
            Assert.Equal(SplitSkipReason.Corrupt, SplitSkipReport.ReasonOf(FileResult("x.pdf", null, "broken")));

            Assert.Contains("fail.csv", SplitSkipReport.Describe(FileResult("part.pdf", partial)));
            Assert.Equal("broken", SplitSkipReport.Describe(FileResult("x.pdf", null, "broken")));
            Assert.Equal("", SplitSkipReport.Describe(FileResult("ok.pdf", Ok(1))));
        }

        [Fact]
        public void Write_ListsOnlyProblemFilesWithReason()
        {
            var files = new[]
            {
                FileResult("ok.pdf", Ok(2)),
                FileResult("sub-broken.pdf", null, "Trailer, not found", SplitSkipReason.Corrupt),
                FileResult("nobm.pdf", Ok(0)),
            };

            string path = SplitSkipReport.Write(files, _dir.File("logs"))!;
            string[] lines = System.IO.File.ReadAllLines(path);

            Assert.StartsWith("split-skipped-", Path.GetFileName(path));
            Assert.Equal("File,RelativeFolder,Reason,Error", lines[0].TrimStart('\uFEFF'));
            Assert.Equal(3, lines.Length);
            Assert.Contains(lines, l => l.Contains(",\"sub\",Corrupt,\"Trailer, not found\"", StringComparison.Ordinal));
            Assert.Contains(lines, l => l.Contains(",NoBookmark,", StringComparison.Ordinal));
            Assert.DoesNotContain(lines, l => l.Contains("ok.pdf", StringComparison.Ordinal));
        }

        [Fact]
        public void Write_NothingWhenAllSucceeded() =>
            Assert.Null(SplitSkipReport.Write([FileResult("ok.pdf", Ok(1))], _dir.File("logs")));
    }

    public class SplitNameRegistryTests
    {
        private static readonly string[] ExpectedSecondPlanNames = { "A001_3.pdf", "B.pdf", "A001_2_2.pdf" };

        [Fact]
        public void Reserve_RenamesDuplicatesCaseInsensitively()
        {
            var names = new SplitNameRegistry();

            Assert.Equal("A001.pdf", names.Reserve("A001.pdf"));
            Assert.Equal("a001_2.pdf", names.Reserve("a001.pdf"));
            Assert.Equal("A001_3.pdf", names.Reserve("A001.pdf"));
            Assert.Equal(2, names.RenamedCount);
        }

        [Fact]
        public void Apply_RenamesAgainstEarlierPlansAndCountsRenames()
        {
            var names = new SplitNameRegistry();
            var first = new SplitPlan(5, 2, [new SplitJob(1, "A001", "A001.pdf", 1, 2), new SplitJob(2, "A001", "A001_2.pdf", 3, 3)], 0, 1, TimeSpan.Zero);
            var second = new SplitPlan(5, 3, [new SplitJob(1, "A001", "A001.pdf", 1, 1), new SplitJob(2, "B", "B.pdf", 2, 2), new SplitJob(3, "A001", "A001_2.pdf", 3, 3)], 0, 1, TimeSpan.Zero);

            var firstApplied = names.Apply(first);
            var secondApplied = names.Apply(second);

            Assert.Equal(1, firstApplied.RenamedFiles);                // ต้นฉบับแรกไม่ถูกเปลี่ยนชื่อเพิ่ม
            Assert.Equal(ExpectedSecondPlanNames, secondApplied.Jobs.Select(j => j.FileName));
            Assert.Equal(3, secondApplied.RenamedFiles);               // 1 จากแผนเดิม + 2 ที่ซ้ำข้ามต้นฉบับ
        }
    }

    public sealed class SourceDisposalTests : IDisposable
    {
        private readonly TempDir _dir = new();

        public void Dispose() => _dir.Dispose();

        private sealed class FakeRecycleBin(bool supported) : IRecycleBin
        {
            public List<string> Sent { get; } = [];

            public bool IsSupported(string path) => supported;

            public bool Send(string path)
            {
                Sent.Add(path);
                File.Delete(path);
                return true;
            }
        }

        [Fact]
        public void Delete_SendsToRecycleBin()
        {
            string file = _dir.Write("a.pdf", "x");
            var bin = new FakeRecycleBin(supported: true);

            var result = SourceDisposal.Apply(new SplitSource(file, ""), new SourceDisposalSettings(true, null), bin);

            Assert.True(result.Succeeded);
            Assert.Equal(file, Assert.Single(bin.Sent));
            Assert.False(File.Exists(file));
        }

        [Fact]
        public void Delete_RefusesDrivesWithoutRecycleBin()
        {
            string file = _dir.Write("a.pdf", "x");
            var bin = new FakeRecycleBin(supported: false);

            var result = SourceDisposal.Apply(new SplitSource(file, ""), new SourceDisposalSettings(true, null), bin);

            Assert.False(result.Succeeded);
            Assert.Empty(bin.Sent);
            Assert.True(File.Exists(file));                // ไม่ลบถาวรแทน
        }

        [Fact]
        public void Move_KeepsRelativeFolderAndNumbersDuplicates()
        {
            string done = _dir.File("done");
            Directory.CreateDirectory(Path.Combine(done, "2026"));
            File.WriteAllText(Path.Combine(done, "2026", "a.pdf"), "old");
            File.WriteAllText(Path.Combine(done, "2026", "a_2.pdf"), "old2");
            string file = _dir.Write("a.pdf", "new");

            var result = SourceDisposal.Apply(new SplitSource(file, "2026"), new SourceDisposalSettings(false, done));

            Assert.True(result.Succeeded);
            Assert.Equal(Path.Combine(done, "2026", "a_3.pdf"), result.Message);
            Assert.Equal("new", File.ReadAllText(result.Message));
            Assert.False(File.Exists(file));
        }

        [Fact]
        public void Move_MissingSourceReportsFailure()
        {
            var result = SourceDisposal.Apply(new SplitSource(_dir.File("none.pdf"), ""), new SourceDisposalSettings(false, _dir.File("done")));
            Assert.False(result.Succeeded);
        }

        [Fact]
        public void None_KeepsSource()
        {
            string file = _dir.Write("a.pdf", "x");
            Assert.True(SourceDisposal.Apply(new SplitSource(file, ""), SourceDisposalSettings.None).Succeeded);
            Assert.True(File.Exists(file));
            Assert.Equal("kept in place", SourceDisposalSettings.None.Describe());
        }
    }
}
