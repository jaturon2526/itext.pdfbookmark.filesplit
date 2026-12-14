using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace itext.pdfbookmark.filesplit.Pdf.Extraction
{
    /// <summary>
    /// One element a data field recognized. X/Y/Width/Height are pdf2Data's box in PDF user space (origin bottom-left, pt).
    /// Type: "text" (Value), "table" (Rows) or "image" (no value).
    /// </summary>
    public sealed record Pdf2DataElement(int Page, float X, float Y, float Width, float Height, string Type, string? Value, IReadOnlyList<IReadOnlyList<string>>? Rows)
    {
        public const string TextType = "text";
        public const string TableType = "table";
        public const string ImageType = "image";

        /// <summary>Single-line text for display: tables as "a | b / c | d", images as "(image)".</summary>
        public string DisplayText => Type switch
        {
            TableType => string.Join(" / ", (Rows ?? []).Select(r => string.Join(" | ", r))),
            ImageType => "(image)",
            _ => Value ?? "",
        };
    }

    /// <summary>A template data field with its pdf2Data message (warning/error) and recognized elements (empty = not found).</summary>
    public sealed record Pdf2DataField(string Name, string? Message, IReadOnlyList<Pdf2DataElement> Elements);

    /// <summary>Recognition result of one file, written as JSON by <see cref="Pdf2DataJson"/>.</summary>
    public sealed record Pdf2DataDocument(string File, string Template, int Correct, int Warnings, int Errors, IReadOnlyList<Pdf2DataField> Fields);

    /// <summary>
    /// JSON output for pdf2data. pdf2Data 3.0.x (the version the license covers) has no JSON export — RecognizeToJson
    /// arrived in 3.1 — so the JSON is built from ParsingResult. Values are written exactly as pdf2Data returned them.
    /// </summary>
    public static class Pdf2DataJson
    {
        /// <summary>Keep Thai and other non-ASCII text readable (still escapes &lt; &gt; &amp; and quotes).</summary>
        private static readonly JsonWriterOptions Options = new()
        {
            Indented = true,
            Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        };

        public static void Write(string path, Pdf2DataDocument document)
        {
            ArgumentNullException.ThrowIfNull(document);
            using var stream = File.Create(path);
            Write(stream, document);
        }

        public static string Serialize(Pdf2DataDocument document)
        {
            using var stream = new MemoryStream();
            Write(stream, document);
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        private static void Write(Stream stream, Pdf2DataDocument document)
        {
            using var json = new Utf8JsonWriter(stream, Options);
            json.WriteStartObject();
            json.WriteString("file", document.File);
            json.WriteString("template", document.Template);

            json.WriteStartObject("statistics");
            json.WriteNumber("correct", document.Correct);
            json.WriteNumber("warnings", document.Warnings);
            json.WriteNumber("errors", document.Errors);
            json.WriteEndObject();

            json.WriteStartObject("fields");
            foreach (var field in document.Fields)
            {
                json.WriteStartObject(field.Name);
                if (string.IsNullOrWhiteSpace(field.Message)) json.WriteNull("message");
                else json.WriteString("message", field.Message);

                json.WriteStartArray("values");
                foreach (var element in field.Elements) WriteElement(json, element);
                json.WriteEndArray();
                json.WriteEndObject();
            }
            json.WriteEndObject();
            json.WriteEndObject();
        }

        private static void WriteElement(Utf8JsonWriter json, Pdf2DataElement element)
        {
            json.WriteStartObject();
            json.WriteString("type", element.Type);
            json.WriteNumber("page", element.Page);
            json.WriteStartObject("bbox");
            json.WriteNumber("x", Math.Round(element.X, 2));
            json.WriteNumber("y", Math.Round(element.Y, 2));
            json.WriteNumber("width", Math.Round(element.Width, 2));
            json.WriteNumber("height", Math.Round(element.Height, 2));
            json.WriteEndObject();

            if (element.Type == Pdf2DataElement.TableType)
            {
                json.WriteStartArray("rows");
                foreach (var row in element.Rows ?? [])
                {
                    json.WriteStartArray();
                    foreach (string cell in row) json.WriteStringValue(cell);
                    json.WriteEndArray();
                }
                json.WriteEndArray();
            }
            else if (element.Type == Pdf2DataElement.TextType)
            {
                json.WriteString("value", element.Value ?? "");
            }
            json.WriteEndObject();
        }
    }
}
