using System.Text.RegularExpressions;
using itext.pdfbookmark.filesplit.IO;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Pdf;
using itext.pdfbookmark.filesplit.Pdf.Redaction;

namespace itext.pdfbookmark.filesplit.Tests
{
    public class RedactionRulesTests
    {
        [Fact]
        public void AddPattern_InvalidRegexThrows() =>
            Assert.Throws<ArgumentException>(() => new RedactionRules().AddPattern("x", "(abc", ignoreCase: false));

        [Fact]
        public void AddPattern_CompilesWithTimeoutAndCaseOption()
        {
            var rules = new RedactionRules();
            rules.AddPattern("x", "secret", ignoreCase: true);

            var regex = rules.Patterns.Single().Pattern;
            Assert.Equal(RedactionRules.MatchTimeout, regex.MatchTimeout);
            Assert.Matches(regex, "TOP SECRET");
        }

        [Fact]
        public void CatastrophicRegex_TimesOutInsteadOfHanging()
        {
            var rules = new RedactionRules();
            rules.AddPattern("redos", "(a+)+$", ignoreCase: false);

            Assert.Throws<RegexMatchTimeoutException>(() => rules.Patterns[0].Pattern.IsMatch(new string('a', 40) + "!"));
        }

        [Theory]
        [InlineData("thai-id", "id 1-2345-67890-12-3 end")]
        [InlineData("phone", "call 081-234-5678")]
        [InlineData("email", "mail user.name@mail.example.co.th now")]
        [InlineData("bank-account", "acct 123-4-56789-0")]
        [InlineData("credit-card", "card 4111 1111 1111 1111")]
        public void Presets_MatchTypicalValues(string preset, string text)
        {
            var rules = new RedactionRules();
            rules.AddPresets(preset, ignoreCase: false);
            Assert.Matches(rules.Patterns[0].Pattern, text);
        }

        [Fact]
        public void EmailPreset_IsLinearOnLongInputWithoutAt()
        {
            var rules = new RedactionRules();
            rules.AddPresets("email", ignoreCase: false);
            Assert.DoesNotMatch(rules.Patterns[0].Pattern, "x@" + new string('a', 20_000));
        }

        [Fact]
        public void AddPresets_UnknownThrows() =>
            Assert.Throws<ArgumentException>(() => new RedactionRules().AddPresets("nope", false));

        [Fact]
        public void AddInlineAreas_ParsesPagesAndUnits()
        {
            var rules = new RedactionRules();
            rules.AddInlineAreas("1:10,20,30,40; all:0,0,1,1", RedactionRules.UnitScale("mm"), null);

            Assert.Equal(2, rules.Areas.Count);
            Assert.True(PageRange.Contains(rules.Areas[0].Pages, 1));
            Assert.False(PageRange.Contains(rules.Areas[0].Pages, 2));
            Assert.Null(rules.Areas[1].Pages);
            Assert.Equal(10 * 72f / 25.4f, rules.Areas[0].Left, 3);
        }

        [Theory]
        [InlineData("1-10,20,30,40")]
        [InlineData("1:10,20,30")]
        [InlineData("1:10,20,0,40")]
        [InlineData("1:a,20,30,40")]
        public void AddInlineAreas_InvalidThrows(string spec) =>
            Assert.Throws<ArgumentException>(() => new RedactionRules().AddInlineAreas(spec, 1, null));

        [Fact]
        public void AreaAndPatternFiles()
        {
            using var dir = new TempDir();
            var rules = new RedactionRules();
            rules.AddAreaFile(dir.Write("a.csv", "pages,left,top,width,height,color\n# skip\n1-2,1,2,3,4,#FF0000\n*,0,0,5,5\n"), 1, null);
            rules.AddPatternFile(dir.Write("r.txt", "# comment\n\nCN-\\d{4}\n"), false);

            Assert.Equal(2, rules.Areas.Count);
            Assert.NotNull(rules.Areas[0].Color);
            Assert.Single(rules.Patterns);
            Assert.Throws<FileNotFoundException>(() => rules.AddAreaFile(dir.File("x.csv"), 1, null));
            Assert.Throws<FileNotFoundException>(() => rules.AddPatternFile(dir.File("x.txt"), false));
        }

        [Fact]
        public void ParseColorAndUnits()
        {
            Assert.NotNull(RedactionRules.ParseColor("black"));
            Assert.NotNull(RedactionRules.ParseColor("WHITE"));
            Assert.Null(RedactionRules.ParseColor("none"));
            Assert.NotNull(RedactionRules.ParseColor("#00ff00"));
            Assert.Throws<ArgumentException>(() => RedactionRules.ParseColor("purple"));
            Assert.Equal(72f, RedactionRules.UnitScale("in"));
            Assert.Equal(1f, RedactionRules.UnitScale(null));
            Assert.Throws<ArgumentException>(() => RedactionRules.UnitScale("ft"));
        }
    }

    public sealed class FileUtilTests : IDisposable
    {
        private readonly TempDir _dir = new();

        public void Dispose() => _dir.Dispose();

        [Fact]
        public void EnsureParentFolder_CreatesMissingFolders()
        {
            string file = _dir.File("a/b/c.txt");
            FileUtil.EnsureParentFolder(file);
            Assert.True(Directory.Exists(Path.GetDirectoryName(file)));
            FileUtil.EnsureParentFolder("relative-file-only.txt");   // ไม่มีโฟลเดอร์ = ไม่ทำอะไร
        }

        [Fact]
        public void TryDelete_ExistingAndMissing()
        {
            string file = _dir.Write("x.txt", "x");
            Assert.True(FileUtil.TryDelete(file));
            Assert.False(File.Exists(file));
            Assert.True(FileUtil.TryDelete(file));
        }

        [Fact]
        public void WriteAtomic_ReplacesContentAndLeavesNoTempFiles()
        {
            string file = _dir.Write("cfg.json", "old");
            FileUtil.WriteAllTextAtomic(file, "new");

            Assert.Equal("new", File.ReadAllText(file));
            Assert.Single(Directory.GetFiles(_dir.Path));
        }

        [Fact]
        public void EnsureDifferent_SameFileThrows()
        {
            string file = _dir.File("a.pdf");
            Assert.Throws<ArgumentException>(() => FileUtil.EnsureDifferent(file, file));
            FileUtil.EnsureDifferent(file, _dir.File("b.pdf"));
        }

        [Fact]
        public void LooksLikeFolder()
        {
            Assert.True(FileUtil.LooksLikeFolder(_dir.Path));
            Assert.True(FileUtil.LooksLikeFolder("not-there" + Path.DirectorySeparatorChar));
            Assert.False(FileUtil.LooksLikeFolder(_dir.File("file.pdf")));
        }
    }

    public sealed class PdfBatchTests : IDisposable
    {
        private readonly TempDir _dir = new();
        private static readonly string[] ExpectedPdfNames = { "a.pdf", "b.pdf" };
        private static readonly int[] ExpectedCleanedValues = { 2, 4, 6 };

        public void Dispose() => _dir.Dispose();

        [Fact]
        public void BuildJobs_SingleFileDefaultsNextToSource()
        {
            string input = _dir.Write("doc.pdf", "x");
            var job = Assert.Single(PdfBatch.BuildJobs(input, null, "_x"));
            Assert.Equal(_dir.File("doc_x.pdf"), job.Output);

            var intoFolder = Assert.Single(PdfBatch.BuildJobs(input, _dir.Path + Path.DirectorySeparatorChar + "out" + Path.DirectorySeparatorChar, "_x"));
            Assert.EndsWith(Path.Combine("out", "doc.pdf"), intoFolder.Output);

            Assert.Throws<ArgumentException>(() => PdfBatch.BuildJobs(input, input, "_x"));
        }

        [Fact]
        public void BuildJobs_FolderInput()
        {
            string src = Directory.CreateDirectory(_dir.File("src")).FullName;
            File.WriteAllText(Path.Combine(src, "b.pdf"), "x");
            File.WriteAllText(Path.Combine(src, "a.pdf"), "x");
            File.WriteAllText(Path.Combine(src, "note.txt"), "x");

            var jobs = PdfBatch.BuildJobs(src, _dir.File("out"), "_x");
            Assert.Equal(ExpectedPdfNames, jobs.Select(j => Path.GetFileName(j.Output)));

            Assert.Throws<ArgumentException>(() => PdfBatch.BuildJobs(src, null, "_x"));               // ต้องระบุ output
            Assert.Throws<ArgumentException>(() => PdfBatch.BuildJobs(src, src, "_x"));                // เขียนทับต้นฉบับ
            Assert.Equal(2, PdfBatch.BuildJobs(src, null, "_x", writesOutput: false).Count);         // โหมดอ่านอย่างเดียว
            string empty = Directory.CreateDirectory(_dir.File("empty")).FullName;
            Assert.Throws<ArgumentException>(() => PdfBatch.BuildJobs(empty, null, "_x"));             // โฟลเดอร์ไม่มี PDF
        }

        [Fact]
        public void BuildJobs_MissingInputThrows() =>
            Assert.Throws<FileNotFoundException>(() => PdfBatch.BuildJobs(_dir.File("none.pdf"), null, "_x"));

        [Fact]
        public void RunParallel_CollectsFailuresAndCleansUp()
        {
            var cleaned = new System.Collections.Concurrent.ConcurrentBag<int>();
            var failures = PdfBatch.RunParallel(
                Enumerable.Range(1, 6),
                3,
                "test",
                i => $"job{i}",
                i => { if (i % 2 == 0) throw new InvalidOperationException($"bad {i}"); },
                i => cleaned.Add(i),
                CancellationToken.None);

            Assert.Equal(3, failures.Count);
            Assert.Contains(failures, f => f.File == "job4" && f.Error == "bad 4");
            Assert.Equal(ExpectedCleanedValues, cleaned.Order());
        }
    }

    public sealed class AppLogTests : IDisposable
    {
        private readonly TempDir _dir = new();

        public void Dispose()
        {
            AppLog.Shutdown();
            _dir.Dispose();
        }

        [Fact]
        public void WritesEveryLevelToLogFile()
        {
            AppLog.Initialize(_dir.Path);
            AppLog.Info("info-msg {not-a-placeholder}");
            AppLog.Warn("warn-msg");
            AppLog.Error("error-msg", new InvalidOperationException("boom"));
            AppLog.Debug("debug-msg");   // ต่ำกว่า Information → ไม่ถูกเขียน
            AppLog.FileOnlyInfo("file-info");
            AppLog.FileOnlyWarn("file-warn");
            AppLog.FileOnlyError("file-error");
            string logFile = AppLog.CurrentLogFile!;
            AppLog.Shutdown();

            string log = File.ReadAllText(logFile);
            Assert.Contains("info-msg {not-a-placeholder}", log);
            Assert.Contains("[WRN] App: warn-msg", log);
            Assert.Contains("boom", log);
            Assert.DoesNotContain("debug-msg", log);
            Assert.Contains("file-info", log);
            Assert.Contains("file-warn", log);
            Assert.Contains("file-error", log);
        }

        [Fact]
        public void LoggingWithoutInitializeIsSafe()
        {
            AppLog.Shutdown();
            var ex = Record.Exception(() =>
            {
                AppLog.FileOnlyInfo("ignored");
                AppLog.Debug("ignored");
            });
            Assert.Null(ex);
        }
    }
}
