using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Logging
{
    /// <summary>
    /// ILoggerProvider แบบเขียนไฟล์รายวัน (ไม่ต้องพึ่ง library ภายนอก)
    /// เปิดไฟล์ค้างไว้ตัวเดียวแล้วเขียนต่อ (ไม่เปิด/ปิดไฟล์ทุกบรรทัด) เพราะงาน split แบบ parallel อาจมี log จำนวนมาก
    /// </summary>
    public sealed class FileLoggerProvider : ILoggerProvider
    {
        private readonly object _sync = new();
        private readonly LogLevel _minLevel;
        private StreamWriter? _writer;
        private string? _writerPath;
        private bool _disposed;
        private bool _writeFailureReported;

        public FileLoggerProvider(string directory, LogLevel minLevel = LogLevel.Information)
        {
            LogDirectory = directory;
            _minLevel = minLevel;
        }

        public string LogDirectory { get; }

        public string CurrentFile => Path.Combine(LogDirectory, $"itext-utils-{DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log");

        public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

        public void Dispose()
        {
            lock (_sync)
            {
                _disposed = true;
                _writer?.Dispose();
                _writer = null;
                _writerPath = null;
            }
        }

        internal bool IsEnabled(LogLevel level) => level != LogLevel.None && level >= _minLevel;

        internal void Write(string category, LogLevel level, string message, Exception? exception)
        {
            var sb = new StringBuilder()
                .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
                .Append(" [").Append(ShortLevel(level)).Append("] ")
                .Append(category).Append(": ")
                .Append(message);

            if (exception != null)
            {
                sb.AppendLine().Append(exception);
            }
            sb.AppendLine();

            lock (_sync)
            {
                if (_disposed) return;
                try
                {
                    string path = CurrentFile;
                    if (_writer == null || _writerPath != path)       // เริ่มไฟล์ใหม่เมื่อข้ามวัน
                    {
                        _writer?.Dispose();
                        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                        _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { AutoFlush = true };
                        _writerPath = path;
                    }
                    _writer.Write(sb.ToString());
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
                {
                    // เขียน log ไม่ได้ต้องไม่ทำให้งานหลักล้ม — แจ้งบน stderr ครั้งเดียว ไม่ให้ console ท่วม
                    ReportWriteFailureOnce(ex);
                }
            }
        }

        private void ReportWriteFailureOnce(Exception ex)
        {
            if (_writeFailureReported) return;
            _writeFailureReported = true;
            Console.Error.WriteLine(Msg.F("Log_WriteFailed", LogDirectory, ex.Message));
        }

        private static string ShortLevel(LogLevel level) => level switch
        {
            LogLevel.Trace => "TRC",
            LogLevel.Debug => "DBG",
            LogLevel.Information => "INF",
            LogLevel.Warning => "WRN",
            LogLevel.Error => "ERR",
            LogLevel.Critical => "CRT",
            _ => "---",
        };

        private sealed class FileLogger : ILogger
        {
            private readonly FileLoggerProvider _provider;
            private readonly string _category;

            public FileLogger(FileLoggerProvider provider, string category)
            {
                _provider = provider;
                _category = category;
            }

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => _provider.IsEnabled(logLevel);

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (!IsEnabled(logLevel)) return;
                _provider.Write(_category, logLevel, formatter(state, exception), exception);
            }
        }
    }
}
