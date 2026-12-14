using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using iText.Kernel.Pdf;

namespace itext.pdfbookmark.filesplit.Pdf
{
    /// <summary>
    /// --compress: lossless size reduction with iText core only (no extra license).
    /// Object streams + compressed xref (PDF 1.5+), and Flate streams re-encoded at the best level.
    /// Split files copy the same images/fonts from one source again and again, so re-encoded bytes are
    /// cached by content hash: the slow deflate runs once per distinct stream, not once per output file.
    /// </summary>
    internal static class SplitCompression
    {
        /// <summary>Streams at least this large go through the shared cache (images, fonts).</summary>
        internal const int CacheMinBytes = 8 * 1024;

        /// <summary>Upper bound of cached streams; the cache is cleared when it fills (memory guard).</summary>
        internal const int MaxCacheEntries = 512;

        private static readonly ConcurrentDictionary<string, byte[]?> Cache = new(StringComparer.Ordinal);

        /// <summary>Writer settings for a compressed output file.</summary>
        public static WriterProperties Apply(WriterProperties properties, PdfVersion version)
        {
            properties.SetCompressionLevel(CompressionConstants.BEST_COMPRESSION);

            // object streams / xref streams need PDF 1.5+ — a 1.4 file keeps the classic xref table
            if (version.CompareTo(PdfVersion.PDF_1_5) >= 0) properties.SetFullCompressionMode(true);
            return properties;
        }

        /// <summary>
        /// Re-encodes every plain Flate (or unfiltered) stream when the result is smaller.
        /// Skips streams with DecodeParms (predictors), filter chains and other filters, so decoding stays identical.
        /// </summary>
        /// <returns>Number of streams replaced.</returns>
        public static int RecompressStreams(PdfDocument document)
        {
            int count = 0;
            int total = document.GetNumberOfPdfObjects();
            for (int i = 1; i < total; i++)
            {
                if (document.GetPdfObject(i) is not PdfStream stream || !CanRecompress(stream)) continue;

                byte[] raw = stream.GetBytes(false);
                byte[]? smaller = raw.Length >= CacheMinBytes ? Cached(stream, raw) : Encode(stream, raw);
                if (smaller is null) continue;

                // SetData drops /Filter, so put it back afterwards: with /FlateDecode present
                // iText writes the bytes as they are (no second deflate)
                stream.SetData(smaller);
                stream.Put(PdfName.Filter, PdfName.FlateDecode);
                count++;
            }
            return count;
        }

        internal static bool CanRecompress(PdfStream stream)
        {
            if (stream.IsFlushed() || stream.ContainsKey(PdfName.DecodeParms)) return false;

            var filter = stream.Get(PdfName.Filter);
            return filter is null || PdfName.FlateDecode.Equals(filter);
        }

        internal static void ClearCache() => Cache.Clear();

        private static byte[]? Cached(PdfStream stream, byte[] raw)
        {
            string key = (stream.Get(PdfName.Filter) is null ? "N" : "F") + Convert.ToHexString(SHA256.HashData(raw));
            if (Cache.TryGetValue(key, out var hit)) return hit;

            if (Cache.Count >= MaxCacheEntries) Cache.Clear();
            var encoded = Encode(stream, raw);
            Cache.TryAdd(key, encoded);
            return encoded;
        }

        /// <summary>Deflate at the smallest size; null when it would not be smaller than the current bytes.</summary>
        private static byte[]? Encode(PdfStream stream, byte[] raw)
        {
            byte[] decoded = stream.Get(PdfName.Filter) is null ? raw : stream.GetBytes(true);

            using var buffer = new MemoryStream(decoded.Length / 2 + 64);
            using (var zlib = new ZLibStream(buffer, CompressionLevel.SmallestSize, leaveOpen: true))
            {
                zlib.Write(decoded);
            }
            return buffer.Length < raw.Length ? buffer.ToArray() : null;
        }
    }
}
