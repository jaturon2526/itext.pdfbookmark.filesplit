using itext.pdfbookmark.filesplit.Cli;
using itext.pdfbookmark.filesplit.Commands;
using itext.pdfbookmark.filesplit.Pdf;

namespace itext.pdfbookmark.filesplit.Tests
{
    public class ParsedArgsTests
    {
        [Fact]
        public void Parse_LongShortInlineAndAliases()
        {
            var args = Args.For("split", "--input", "in.pdf", "-o", "out", "--threads=4", "--dry-run");

            Assert.Equal("in.pdf", args.Get(OptionNames.InputFile));
            Assert.Equal("out", args.Get(OptionNames.OutputPath));
            Assert.Equal("4", args.Get(OptionNames.Threads));
            Assert.True(args.GetFlag("dry-run"));
            Assert.Equal("ArchiveFilename", args.Get("bookmark-target"));   // ค่าเริ่มต้น
            Assert.False(args.GetFlag("smart-mode"));
        }

        [Fact]
        public void Parse_TrimsQuotes() =>
            Assert.Equal("D:\\a b", Args.For("split", "-i", "\"D:\\a b\"", "-o", "x").Get(OptionNames.InputFile));

        [Theory]
        [InlineData("--zz 1")]          // ไม่รู้จัก option
        [InlineData("-i a -o")]         // option ไม่มีค่า
        [InlineData("-o x")]            // ขาด option ที่จำเป็น
        public void Parse_InvalidThrows(string tokens) =>
            Assert.Throws<ArgumentException>(() => Args.For("split", tokens.Split(' ')));

        [Theory]
        [InlineData("y", true)]
        [InlineData("YES", true)]
        [InlineData("1", true)]
        [InlineData("false", false)]
        public void GetFlag_AcceptsCommonTrueValues(string value, bool expected)
        {
            var args = new ParsedArgs();
            args.Set("flag", value);
            Assert.Equal(expected, args.GetFlag("flag"));
        }

        [Fact]
        public void GetRequired_MissingThrows() =>
            Assert.Throws<ArgumentException>(() => new ParsedArgs().GetRequired("x"));
    }

    public class ArgReaderTests
    {
        private static ParsedArgs With(string name, string value)
        {
            var args = new ParsedArgs();
            args.Set(name, value);
            return args;
        }

        [Fact]
        public void GetInt_DefaultRangeAndErrors()
        {
            Assert.Equal(7, new ParsedArgs().GetInt("n", 7, 1, 10));
            Assert.Equal(3, With("n", "3").GetInt("n", 7, 1, 10));
            Assert.Throws<ArgumentException>(() => With("n", "11").GetInt("n", 7, 1, 10));
            Assert.Throws<ArgumentException>(() => With("n", "x").GetInt("n", 7, 1, 10));
        }

        [Fact]
        public void GetThreads_NoOption_UsesCommandDefault()
        {
            Assert.Equal(SplitOptions.DefaultThreads, new ParsedArgs().GetThreads(SplitOptions.DefaultThreads));
            Assert.Equal(Environment.ProcessorCount, new ParsedArgs().GetThreads());
            Assert.Equal(16, With(OptionNames.Threads, "16").GetThreads(SplitOptions.DefaultThreads));
        }

        [Fact]
        public void GetFloat_UsesInvariantCulture()
        {
            Assert.Equal(0.5f, With("f", "0.5").GetFloat("f", 1, 0, 1));
            Assert.Equal(1f, new ParsedArgs().GetFloat("f", 1, 0, 1));
            Assert.Throws<ArgumentException>(() => With("f", "2").GetFloat("f", 1, 0, 1));
        }

        [Fact]
        public void GetThreads_DefaultsToProcessorCount()
        {
            Assert.Equal(Environment.ProcessorCount, new ParsedArgs().GetThreads());
            Assert.Throws<ArgumentException>(() => With(OptionNames.Threads, "0").GetThreads());
        }

        [Fact]
        public void PathHelpers()
        {
            Assert.Null(new ParsedArgs().GetFullPathOrNull("p"));
            Assert.Null(With("p", "").GetNonEmpty("p"));
            Assert.Equal(Path.GetFullPath("rel"), With("p", "rel").GetFullPathOrNull("p"));
            Assert.Equal(Path.GetFullPath("rel"), With("p", "rel").GetRequiredFullPath("p"));
        }
    }

    public class CommandRunnerTests
    {
        [Fact]
        public void UnknownCommand_ReturnsInvalidArguments() =>
            Assert.Equal(ExitCodes.InvalidArguments, CommandRunner.Run(["nope"]));

        [Fact]
        public void BadOption_ReturnsInvalidArguments() =>
            Assert.Equal(ExitCodes.InvalidArguments, CommandRunner.Run(["split", "--zz", "1"]));

        [Fact]
        public void Help_ForEveryCommand_Succeeds()
        {
            Assert.Equal(ExitCodes.Success, CommandRunner.Run(["help"]));
            foreach (var command in CommandCatalog.All.Where(c => c.Name != "help"))
            {
                Assert.Equal(ExitCodes.Success, CommandRunner.Run([command.Name, "--help"]));
                Assert.Equal(ExitCodes.Success, HelpPrinter.PrintFor(command.Name));
            }
            Assert.Equal(ExitCodes.InvalidArguments, HelpPrinter.PrintFor("nope"));
        }

        [Fact]
        public void Execute_ArgumentErrorFromHandler_ReturnsInvalidArguments()
        {
            // watermark ต้องมี --text → handler โยน ArgumentException → exit code 2
            var args = Args.For("watermark", "-i", "x.pdf");
            Assert.Equal(ExitCodes.InvalidArguments, CommandRunner.Execute(CommandCatalog.Find("watermark")!, args));
        }

        [Fact]
        public void Catalog_SharedOptionsUseCommonNames()
        {
            foreach (var command in CommandCatalog.All.Where(c => c.FindOption("--input-file") != null))
            {
                Assert.True(command.FindOption("--" + OptionNames.InputAlias)?.Name == OptionNames.InputFile, command.Name);
                Assert.NotNull(command.FindOption("-i"));
            }
        }
    }
}
