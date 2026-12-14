using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using iText.Kernel.Pdf;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf.Extraction
{
    /// <summary>Where a field value was found: the field line (index in <see cref="ExtractDefinition.Fields"/>) and the absolute page.</summary>
    public readonly record struct FieldHit(int Line, int Page);

    /// <summary>
    /// One output row: the value of every field name (order of <see cref="ExtractDefinition.FieldNames"/>), where each
    /// value was found (null = not found), and the rows of every table (order of <see cref="ExtractDefinition.Tables"/>).
    /// </summary>
    public sealed record ExtractRecord(string File, int Record, int StartPage, int EndPage, IReadOnlyList<string?> Values)
    {
        public IReadOnlyList<FieldHit?> Hits { get; init; } = [];
        public IReadOnlyList<IReadOnlyList<TableRow>> Tables { get; init; } = [];
    }

    public sealed class ExtractOptions
    {
        public required string Input { get; init; }
        public required ExtractDefinition Definition { get; init; }

        /// <summary>Name of the field that starts a new record on every page where it has a value (null = 1 file = 1 record).</summary>
        public string? RecordBy { get; init; }

        public int MaxDegreeOfParallelism { get; init; } = 1;
    }

    public sealed class ExtractResult
    {
        public List<ExtractRecord> Records { get; } = [];
        public List<(string File, string Error)> Failures { get; } = [];
        public int Files { get; set; }
        public int LeadingPagesSkipped { get; set; }
        public bool Cancelled { get; set; }
        public TimeSpan Elapsed { get; set; }

        /// <summary>Number of records with a value, per field name.</summary>
        public int[] FoundPerField(int fieldCount)
        {
            var found = new int[fieldCount];
            foreach (var record in Records)
            {
                for (int i = 0; i < fieldCount; i++)
                {
                    if (record.Values[i] != null) found[i]++;
                }
            }
            return found;
        }

        /// <summary>Total rows and records without rows, per table.</summary>
        public (int Rows, int EmptyRecords)[] TableStats(int tableCount)
        {
            var stats = new (int Rows, int EmptyRecords)[tableCount];
            foreach (var tables in Records.Select(record => record.Tables))
            {
                for (int i = 0; i < tableCount && i < tables.Count; i++)
                {
                    stats[i].Rows += tables[i].Count;
                    if (tables[i].Count == 0) stats[i].EmptyRecords++;
                }
            }
            return stats;
        }
    }

    /// <summary>
    /// extract: reads fields and tables with our own text reader (<see cref="SplitTextPlanner.RegionTextReader"/> for
    /// field boxes, <see cref="TableReader"/> for tables; broken Thai fixed, no pdf2Data license). Without --record-by every
    /// file is one record and files run in parallel; with --record-by the key field is read on every page (parallel
    /// page ranges, like split --split-by text) and every page with a value starts a new record.
    /// </summary>
    public static class FieldExtractor
    {
        private const int RecordsPerRange = 200;

        public static ExtractResult Run(ExtractOptions options, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(options);
            var stopwatch = Stopwatch.StartNew();
            var key = ResolveKey(options);
            var definition = options.Definition;
            var files = PdfBatch.BuildJobs(options.Input, null, "", writesOutput: false).Select(j => j.Input).ToList();
            var perFile = new List<ExtractRecord>?[files.Count];
            var result = new ExtractResult { Files = files.Count };
            int leading = 0;

            try
            {
                var indexed = files.Select((file, index) => (file, index)).ToList();
                var failures = key is null
                    ? PdfBatch.RunParallel(indexed, options.MaxDegreeOfParallelism, "extract", j => j.file,
                        j => perFile[j.index] = ReadWholeFile(j.file, definition), null, cancellationToken)
                    // one file at a time; the pages of that file are read in parallel
                    : PdfBatch.RunParallel(indexed, 1, "extract", j => j.file,
                        j =>
                        {
                            perFile[j.index] = ReadByRecord(j.file, definition, key, options.MaxDegreeOfParallelism, out int skipped, cancellationToken);
                            Interlocked.Add(ref leading, skipped);
                        }, null, cancellationToken);
                result.Failures.AddRange(failures);
            }
            catch (OperationCanceledException)
            {
                result.Cancelled = true;
            }
            catch (AggregateException ex) when (ex.InnerExceptions.All(e => e is OperationCanceledException))
            {
                result.Cancelled = true;
            }

            foreach (var records in perFile.OfType<List<ExtractRecord>>()) result.Records.AddRange(records);
            result.LeadingPagesSkipped = leading;
            result.Elapsed = stopwatch.Elapsed;
            return result;
        }

        /// <summary>The --record-by field: exactly one line with that name, on page 1 only (it marks the first page of a record).</summary>
        private static ExtractField? ResolveKey(ExtractOptions options)
        {
            if (string.IsNullOrWhiteSpace(options.RecordBy)) return null;
            var fields = options.Definition.Fields;
            var lines = fields.Where(f => string.Equals(f.Name, options.RecordBy, StringComparison.OrdinalIgnoreCase)).ToList();
            if (lines.Count == 0)
            {
                throw new ArgumentException(Msg.F("Extract_RecordByUnknown", options.RecordBy, string.Join(", ", options.Definition.FieldNames)));
            }
            return lines.Count == 1 && lines[0].Pages.IsFirstPageOnly
                ? lines[0]
                : throw new ArgumentException(Msg.F("Extract_RecordByPage", lines[0].Name, string.Join(", ", lines.Select(l => l.Pages))));
        }

        /// <summary>1 file = 1 record.</summary>
        internal static List<ExtractRecord> ReadWholeFile(string file, ExtractDefinition definition)
        {
            using var document = PdfDocuments.OpenRead(file);
            int total = document.GetNumberOfPages();
            var reader = new RecordReader(document, definition);
            return [reader.Read(file, 1, 1, total)];
        }

        private static List<ExtractRecord> ReadByRecord(string file, ExtractDefinition definition, ExtractField key, int threads, out int leadingSkipped, CancellationToken cancellationToken)
        {
            int total;
            using (var document = PdfDocuments.OpenRead(file))
            {
                total = document.GetNumberOfPages();
            }

            // key pattern: the field's regex, or "any text" when it has none
            var settings = new TextSplitSettings(key.Region, key.Pattern ?? AnyText, "", TextGroupMode.Match);
            var grouping = TextPageGrouper.Group(SplitTextPlanner.ReadValues(file, total, settings, threads, cancellationToken), TextGroupMode.Match);
            leadingSkipped = grouping.LeadingPagesSkipped;
            if (grouping.Groups.Count == 0) AppLog.Warn(Msg.F("Extract_RecordByNoMatch", Path.GetFileName(file), key.Name));

            var groups = grouping.Groups;
            var records = new ExtractRecord?[groups.Count];
            var ranges = Enumerable.Range(0, (groups.Count + RecordsPerRange - 1) / RecordsPerRange)
                .Select(i => (Start: i * RecordsPerRange, End: Math.Min(groups.Count, (i + 1) * RecordsPerRange)))
                .ToList();
            try
            {
                Parallel.ForEach(
                    Partitioner.Create(ranges, EnumerablePartitionerOptions.NoBuffering),
                    new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(threads, 1, PdfBatch.MaxThreads), CancellationToken = cancellationToken },
                    range =>
                    {
                        using var document = PdfDocuments.OpenRead(file);
                        var reader = new RecordReader(document, definition);
                        for (int i = range.Start; i < range.End; i++)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            var g = groups[i];
                            records[i] = reader.Read(file, i + 1, g.StartPage, g.EndPage);
                        }
                    });
            }
            catch (AggregateException ex) when (ex.InnerExceptions.Count > 0)
            {
                ExceptionDispatchInfo.Capture(ex.InnerExceptions[0]).Throw();
            }
            return [.. records.OfType<ExtractRecord>()];
        }

        /// <summary>Raw region text where each field was found (or of its first line's first page when not found), for extract --probe.</summary>
        internal static List<string?[]> ReadRegionTexts(string file, ExtractDefinition definition, IEnumerable<ExtractRecord> records)
        {
            using var document = PdfDocuments.OpenRead(file);
            var reader = new SplitTextPlanner.RegionTextReader();
            var texts = new List<string?[]>();
            foreach (var record in records)
            {
                var row = new string?[definition.FieldNames.Count];
                for (int i = 0; i < row.Length; i++)
                {
                    var (line, page) = record.Hits.Count > i && record.Hits[i] is { } hit
                        ? (hit.Line, hit.Page)
                        : FirstLocation(definition, i, record);
                    if (page > 0) row[i] = reader.Read(document.GetPage(page), definition.Fields[line].Region);
                }
                texts.Add(row);
            }
            return texts;
        }

        private static (int Line, int Page) FirstLocation(ExtractDefinition definition, int nameIndex, ExtractRecord record)
        {
            for (int line = 0; line < definition.Fields.Count; line++)
            {
                if (definition.FieldIndex[line] != nameIndex) continue;
                int page = definition.Fields[line].Pages.Resolve(record.StartPage, record.EndPage).FirstOrDefault();
                if (page > 0) return (line, page);
            }
            return (0, 0);
        }

        private static readonly Regex AnyText = new(@"\S(?:[\s\S]*\S)?", RegexOptions.CultureInvariant, TextSplitSettings.MatchTimeout);

        /// <summary>Reads one record at a time from one open document (not thread-safe: one per thread).</summary>
        private sealed class RecordReader(PdfDocument document, ExtractDefinition definition)
        {
            private readonly SplitTextPlanner.RegionTextReader _text = new();
            private readonly TableReader _tables = new(document);

            public ExtractRecord Read(string file, int number, int startPage, int endPage)
            {
                var values = new string?[definition.FieldNames.Count];
                var hits = new FieldHit?[values.Length];
                for (int line = 0; line < definition.Fields.Count; line++)
                {
                    int column = definition.FieldIndex[line];
                    if (values[column] != null) continue;   // an earlier line (fallback order) already found it
                    var field = definition.Fields[line];
                    foreach (int page in field.Pages.Resolve(startPage, endPage))
                    {
                        if (field.Value(_text.Read(document.GetPage(page), field.Region)) is not { } value) continue;
                        values[column] = value;
                        hits[column] = new FieldHit(line, page);
                        break;
                    }
                }

                var tables = definition.Tables.Select(t => (IReadOnlyList<TableRow>)_tables.Read(t, startPage, endPage)).ToList();
                _tables.Clear();
                return new ExtractRecord(file, number, startPage, endPage, values) { Hits = hits, Tables = tables };
            }
        }
    }
}
