using itext.pdfbookmark.filesplit.Commands;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Cli
{
    /// <summary>เมนูโต้ตอบ ใช้ CommandDefinition ชุดเดียวกับโหมด argument แล้วถามค่า option ทีละตัว</summary>
    public static class InteractiveMenu
    {
        public static int Run()
        {
            int lastExitCode = ExitCodes.Success;

            while (true)
            {
                var items = CommandCatalog.MenuItems;

                Console.WriteLine();
                Console.WriteLine("========================================");
                Console.WriteLine("  iText Utils");
                Console.WriteLine("========================================");
                for (int i = 0; i < items.Count; i++)
                {
                    Console.WriteLine($"  {i + 1}. {items[i].MenuTitle}");
                }
                Console.WriteLine("  0. Exit");
                Console.Write(Msg.Get("Menu_Choose"));

                string? choice = Console.ReadLine();
                if (choice == null) return lastExitCode;              // stdin ปิด (เช่น ถูก pipe)
                choice = choice.Trim();

                if (choice == "0" || choice.Equals("q", StringComparison.OrdinalIgnoreCase))
                {
                    return lastExitCode;
                }

                if (!int.TryParse(choice, out int index) || index < 1 || index > items.Count)
                {
                    Console.WriteLine(Msg.Get("Menu_Invalid"));
                    continue;
                }

                var command = items[index - 1];
                var args = PromptOptions(command);
                if (args == null)
                {
                    Console.WriteLine(Msg.Get("Menu_Cancelled"));
                    continue;
                }

                lastExitCode = CommandRunner.Execute(command, args);
                Console.WriteLine();
                Console.WriteLine(lastExitCode == ExitCodes.Success ? Msg.Get("Menu_Done") : Msg.F("Menu_ExitCode", lastExitCode));
            }
        }

        private static ParsedArgs? PromptOptions(CommandDefinition command)
        {
            var args = new ParsedArgs();
            if (command.Options.Count == 0) return args;

            Console.WriteLine();
            Console.WriteLine($"[{command.MenuTitle}] {command.Description}");
            Console.WriteLine(Msg.Get("Menu_RequiredHint"));

            foreach (var o in command.Options)
            {
                bool keepGoing = o.IsFlag ? PromptFlag(o, args) : PromptValue(o, args);
                if (!keepGoing) return null;
            }

            try
            {
                args.ApplyDefaultsAndValidate(command);
                return args;
            }
            catch (ArgumentException ex)
            {
                AppLog.Error(ex.Message);
                return null;
            }
        }

        /// <returns><c>false</c> = ผู้ใช้ยกเลิก (stdin ปิด)</returns>
        private static bool PromptFlag(OptionDefinition o, ParsedArgs args)
        {
            Console.Write($"  {o.Description} (y/N): ");
            string? answer = Console.ReadLine();
            if (answer == null) return false;
            if (answer.Trim().StartsWith('y') || answer.Trim().StartsWith('Y')) args.Set(o.Name, "true");
            return true;
        }

        /// <returns><c>false</c> = ผู้ใช้ยกเลิก (stdin ปิด หรือเว้นว่างช่องที่จำเป็น)</returns>
        private static bool PromptValue(OptionDefinition o, ParsedArgs args)
        {
            Console.Write($"  {o.Description}{Hint(o)}: ");
            string? value = Console.ReadLine();
            if (value == null) return false;

            if (string.IsNullOrWhiteSpace(value)) return !o.Required;
            args.Set(o.Name, value);
            return true;
        }

        private static string Hint(OptionDefinition o)
        {
            if (o.Required) return " *";
            return o.DefaultValue != null ? $" [{o.DefaultValue}]" : Msg.Get("Menu_SkipHint");
        }
    }
}
