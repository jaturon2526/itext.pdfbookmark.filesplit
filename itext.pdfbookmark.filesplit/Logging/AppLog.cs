using System.Globalization;
using iText.Commons;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Logging
{
    /// <summary>
    /// จุดเดียวสำหรับ log: ข้อความของโปรแกรมแสดงบน console + เขียนไฟล์,
    /// ส่วน log ภายในของ iText ถูกส่งเข้าไฟล์เดียวกันผ่าน ITextLogManager
    /// </summary>
    public static class AppLog
    {
        /// <summary>
        /// message template เดียวสำหรับทุก level — ส่งข้อความเป็น argument (structured logging)
        /// ไม่ใช้ข้อความเป็น template ตรงๆ กัน '{' '}' ในชื่อไฟล์ถูกตีความเป็น placeholder
        /// </summary>
        private const string MessageTemplate = "{Message}";

        private static ILoggerFactory _factory = NullLoggerFactory.Instance;
        private static ILogger _logger = NullLogger.Instance;
        private static FileLoggerProvider? _provider;

        public static string? LogDirectory { get; private set; }
        public static string? CurrentLogFile { get; private set; }

        public static void Initialize(string logDirectory)
        {
            Shutdown();
            try
            {
                Directory.CreateDirectory(logDirectory);
                var provider = new FileLoggerProvider(logDirectory);
                _provider = provider;
                _factory = new LoggerFactory(new ILoggerProvider[] { provider });
                _logger = _factory.CreateLogger("App");
                ITextLogManager.SetLoggerFactory(_factory);

                LogDirectory = logDirectory;
                CurrentLogFile = provider.CurrentFile;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                _factory = NullLoggerFactory.Instance;
                _logger = NullLogger.Instance;
                LogDirectory = null;
                CurrentLogFile = null;
                WriteConsole(ConsoleColor.Yellow, Msg.F("Log_CreateFailed", logDirectory, ex.Message), error: true);
            }
        }

        public static void Shutdown()
        {
            if (_factory is not NullLoggerFactory)
            {
                // ถอด factory ออกจาก iText ก่อน dispose — ไม่งั้น iText (static) ถือ factory ที่ถูก dispose แล้ว
                // และคำสั่ง PDF ถัดไปจะล้มด้วย ObjectDisposedException / TypeInitializationException
                ITextLogManager.SetLoggerFactory(NullLoggerFactory.Instance);
                _factory.Dispose();
            }
            _factory = NullLoggerFactory.Instance;
            _logger = NullLogger.Instance;

            // LoggerFactory ไม่ dispose provider ที่ส่งผ่าน constructor ให้ ต้องปิดไฟล์เอง
            _provider?.Dispose();
            _provider = null;
        }

        public static void Debug(string message) => Write(LogLevel.Debug, message);

        public static void Info(string message)
        {
            Console.WriteLine($"{Timestamp()} {message}");
            Write(LogLevel.Information, message);
        }

        public static void Warn(string message)
        {
            WriteConsole(ConsoleColor.Yellow, $"{Timestamp()} WARN  {message}", error: false);
            Write(LogLevel.Warning, message);
        }

        public static void Error(string message, Exception? exception = null)
        {
            WriteConsole(ConsoleColor.Red, $"{Timestamp()} ERROR {message}", error: true);
            Write(LogLevel.Error, message, exception);
        }

        // ---- เขียนเฉพาะไฟล์ log (ใช้กับข้อความจำนวนมาก เช่น ราย bookmark ไม่ให้ console ช้า) ----

        public static void FileOnlyInfo(string message) => Write(LogLevel.Information, message);

        public static void FileOnlyWarn(string message) => Write(LogLevel.Warning, message);

        public static void FileOnlyError(string message, Exception? exception = null) =>
            Write(LogLevel.Error, message, exception);

        /// <summary>
        /// เขียนลงไฟล์ log เฉพาะเมื่อ level นั้นเปิดอยู่ — ตรวจ IsEnabled ก่อน จะได้ไม่สร้าง array ของ argument
        /// ทุกครั้งที่เรียก (สำคัญกับ FileOnlyInfo ที่ถูกเรียกต่อไฟล์ใน batch หลายแสนไฟล์)
        /// </summary>
        private static void Write(LogLevel level, string message, Exception? exception = null)
        {
            if (!_logger.IsEnabled(level)) return;
            _logger.Log(level, exception, MessageTemplate, message);
        }

        private static string Timestamp() => DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);

        private static void WriteConsole(ConsoleColor color, string text, bool error)
        {
            var previous = Console.ForegroundColor;
            Console.ForegroundColor = color;
            if (error) Console.Error.WriteLine(text); else Console.WriteLine(text);
            Console.ForegroundColor = previous;
        }
    }
}
