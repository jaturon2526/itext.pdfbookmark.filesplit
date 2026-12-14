namespace itext.pdfbookmark.filesplit.Cli
{
    /// <summary>นิยาม option ของคำสั่ง เช่น --input / -i</summary>
    public sealed record OptionDefinition(
        string Name,
        string? ShortName,
        string Description,
        bool Required = false,
        bool IsFlag = false,
        string? DefaultValue = null,
        string[]? Aliases = null)
    {
        /// <summary>ตรงกับชื่อหลักหรือชื่อเรียกอื่น (ไม่สนตัวพิมพ์เล็กใหญ่)</summary>
        public bool MatchesLongName(string name) =>
            string.Equals(Name, name, StringComparison.OrdinalIgnoreCase)
            || (Aliases?.Any(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase)) ?? false);
    }

    /// <summary>นิยามคำสั่งหนึ่งคำสั่ง ใช้ร่วมกันทั้งโหมด argument และโหมดเมนู</summary>
    public sealed class CommandDefinition
    {
        public required string Name { get; init; }
        public string[] Aliases { get; init; } = [];
        public required string MenuTitle { get; init; }
        public required string Description { get; init; }
        public IReadOnlyList<OptionDefinition> Options { get; init; } = [];
        public string[] Examples { get; init; } = [];
        public required Func<ParsedArgs, int> Handler { get; init; }

        public bool Matches(string name) =>
            string.Equals(name, Name, StringComparison.OrdinalIgnoreCase)
            || Aliases.Any(a => string.Equals(name, a, StringComparison.OrdinalIgnoreCase));

        public OptionDefinition? FindOption(string token)
        {
            if (token.StartsWith("--", StringComparison.Ordinal))
            {
                var name = token[2..];
                return Options.FirstOrDefault(o => o.MatchesLongName(name));
            }

            if (token.StartsWith('-') && token.Length > 1)
            {
                var shortName = token[1..];
                return Options.FirstOrDefault(o => o.ShortName != null
                    && string.Equals(o.ShortName, shortName, StringComparison.Ordinal));
            }

            return null;
        }
    }
}
