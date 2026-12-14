using itext.pdfbookmark.filesplit.Commands;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Cli
{
    public static class CommandRunner
    {
        private static readonly string[] HelpTokens = ["-h", "--help", "/?", "-?"];

        public static bool IsHelpToken(string token) =>
            HelpTokens.Contains(token, StringComparer.OrdinalIgnoreCase);

        public static int Run(string[] args)
        {
            string name = args[0];

            if (IsHelpToken(name) || string.Equals(name, "help", StringComparison.OrdinalIgnoreCase))
            {
                return HelpPrinter.PrintFor(args.Length > 1 ? args[1] : null);
            }

            var command = CommandCatalog.Find(name);
            if (command == null)
            {
                AppLog.Error(Msg.F("Cli_UnknownCommand", name));
                HelpPrinter.PrintGeneral();
                return ExitCodes.InvalidArguments;
            }

            var rest = args.Skip(1).ToArray();
            if (rest.Any(IsHelpToken))
            {
                HelpPrinter.PrintCommand(command);
                return ExitCodes.Success;
            }

            ParsedArgs parsed;
            try
            {
                parsed = ParsedArgs.Parse(command, rest);
            }
            catch (ArgumentException ex)
            {
                AppLog.Error(ex.Message);
                HelpPrinter.PrintCommand(command);
                return ExitCodes.InvalidArguments;
            }

            return Execute(command, parsed);
        }

        public static int Execute(CommandDefinition command, ParsedArgs args)
        {
            AppLog.Debug($"Run command '{command.Name}'");
            try
            {
                return command.Handler(args);
            }
            catch (ArgumentException ex)
            {
                AppLog.Error(ex.Message);
                return ExitCodes.InvalidArguments;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // fault barrier ชั้นบนสุด: แสดง error ที่อ่านเข้าใจได้ + exit code แทนการปล่อยให้โปรแกรม crash (stack trace อยู่ใน log)
                AppLog.Error(Msg.F("Cli_CommandFailed", command.Name, ex.Message), ex);
                return ExitCodes.Error;
            }
        }
    }
}
