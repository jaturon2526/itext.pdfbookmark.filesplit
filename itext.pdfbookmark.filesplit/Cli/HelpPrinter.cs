using itext.pdfbookmark.filesplit.Commands;
using itext.pdfbookmark.filesplit.Config;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Cli
{
    public static class HelpPrinter
    {
        private static string ExeName => Path.GetFileNameWithoutExtension(Environment.ProcessPath) ?? AppDomain.CurrentDomain.FriendlyName;

        public static int PrintFor(string? commandName)
        {
            if (string.IsNullOrWhiteSpace(commandName))
            {
                PrintGeneral();
                return ExitCodes.Success;
            }

            var command = CommandCatalog.Find(commandName);
            if (command == null)
            {
                Console.WriteLine(Msg.F("Cli_UnknownCommand", commandName));
                PrintGeneral();
                return ExitCodes.InvalidArguments;
            }

            PrintCommand(command);
            return ExitCodes.Success;
        }

        public static void PrintGeneral()
        {
            Console.WriteLine();
            Console.WriteLine($"Usage: {ExeName} <command> [options]");
            Console.WriteLine($"       {ExeName}                  {Msg.Get("Help_NoArgsMenu")}");
            Console.WriteLine();
            Console.WriteLine("Commands:");
            foreach (var c in CommandCatalog.All)
            {
                string names = c.Aliases.Length > 0 ? $"{c.Name} ({string.Join(", ", c.Aliases)})" : c.Name;
                Console.WriteLine($"  {names,-34} {c.Description}");
            }
            Console.WriteLine();
            Console.WriteLine(Msg.F("Help_CommandDetails", ExeName));
            Console.WriteLine();
            Console.WriteLine($"Data folder : {AppPaths.DataDirectory}");
            Console.WriteLine();
            Console.WriteLine(Msg.Get("Help_Language"));
            Console.WriteLine(Msg.Get("Help_ExitCodes"));
            Console.WriteLine();
        }

        public static void PrintCommand(CommandDefinition command)
        {
            Console.WriteLine();
            Console.WriteLine($"{command.Name} - {command.Description}");
            if (command.Aliases.Length > 0)
            {
                Console.WriteLine($"Aliases: {string.Join(", ", command.Aliases)}");
            }
            Console.WriteLine();
            string optionsHint = command.Options.Count > 0 ? " [options]" : "";
            Console.WriteLine($"Usage: {ExeName} {command.Name}{optionsHint}");

            PrintOptions(command.Options);
            PrintExamples(command.Examples);
            Console.WriteLine();
        }

        private static void PrintOptions(IReadOnlyList<OptionDefinition> options)
        {
            if (options.Count == 0) return;

            Console.WriteLine();
            Console.WriteLine("Options:");
            foreach (var o in options)
            {
                Console.WriteLine($"  {OptionUsage(o),-30} {o.Description}{OptionNote(o)}");
            }

            var aliasLines = options
                .Where(o => o.Aliases is { Length: > 0 })
                .Select(o => $"--{o.Name} = {string.Join(", ", o.Aliases!.Select(a => "--" + a))}")
                .ToList();
            if (aliasLines.Count == 0) return;

            Console.WriteLine();
            Console.WriteLine(Msg.Get("Help_OptionAliases"));
            foreach (var line in aliasLines) Console.WriteLine($"  {line}");
        }

        private static string OptionUsage(OptionDefinition o)
        {
            string flag = o.ShortName != null ? $"-{o.ShortName}, --{o.Name}" : $"    --{o.Name}";
            return o.IsFlag ? flag : flag + " <value>";
        }

        private static string OptionNote(OptionDefinition o)
        {
            if (o.Required) return " (required)";
            return o.DefaultValue != null ? $" (default: {o.DefaultValue})" : "";
        }

        private static void PrintExamples(string[] examples)
        {
            if (examples.Length == 0) return;

            Console.WriteLine();
            Console.WriteLine("Examples:");
            foreach (var e in examples)
            {
                Console.WriteLine($"  {ExeName} {e}");
            }
        }
    }
}
