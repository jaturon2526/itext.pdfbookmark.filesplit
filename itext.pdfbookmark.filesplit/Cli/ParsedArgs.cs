using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Cli
{
    /// <summary>
    /// แปลง argument แบบ --name value, --name=value, -n value และ flag (--force)
    /// </summary>
    public sealed class ParsedArgs
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

        public static ParsedArgs Parse(CommandDefinition command, IReadOnlyList<string> tokens)
        {
            var result = new ParsedArgs();

            int i = 0;
            while (i < tokens.Count)
            {
                string raw = tokens[i];
                i++;
                string token = raw;
                string? inlineValue = null;

                int eq = token.IndexOf('=', StringComparison.Ordinal);
                if (token.StartsWith('-') && eq > 0)
                {
                    inlineValue = token[(eq + 1)..];
                    token = token[..eq];
                }

                var option = command.FindOption(token)
                    ?? throw new ArgumentException(Msg.F("Arg_UnknownOption", raw));

                if (option.IsFlag)
                {
                    result.Set(option.Name, inlineValue ?? "true");
                    continue;
                }

                if (inlineValue == null)
                {
                    if (i >= tokens.Count)
                    {
                        throw new ArgumentException(Msg.F("Arg_OptionNeedsValue", option.Name));
                    }
                    inlineValue = tokens[i];   // ค่าของ option อยู่ใน token ถัดไป
                    i++;
                }

                result.Set(option.Name, inlineValue);
            }

            result.ApplyDefaultsAndValidate(command);
            return result;
        }

        public void Set(string name, string value) => _values[name] = value.Trim().Trim('"');

        public bool Has(string name) => _values.ContainsKey(name);

        public string? Get(string name) => _values.TryGetValue(name, out var v) ? v : null;

        public string GetRequired(string name) =>
            Get(name) is { Length: > 0 } v ? v : throw new ArgumentException(Msg.F("Arg_Required", name));

        public bool GetFlag(string name) =>
            Get(name) is { } v && (v.Equals("true", StringComparison.OrdinalIgnoreCase)
                                   || v.Equals("y", StringComparison.OrdinalIgnoreCase)
                                   || v.Equals("yes", StringComparison.OrdinalIgnoreCase)
                                   || v == "1");

        public void ApplyDefaultsAndValidate(CommandDefinition command)
        {
            foreach (var option in command.Options)
            {
                if (!Has(option.Name) && option.DefaultValue != null)
                {
                    _values[option.Name] = option.DefaultValue;
                }

                if (option.Required && string.IsNullOrWhiteSpace(Get(option.Name)))
                {
                    throw new ArgumentException(Msg.F("Arg_Required", option.Name));
                }
            }
        }
    }
}
