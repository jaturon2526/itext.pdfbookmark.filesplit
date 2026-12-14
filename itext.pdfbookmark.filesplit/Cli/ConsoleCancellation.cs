using itext.pdfbookmark.filesplit.Logging;

namespace itext.pdfbookmark.filesplit.Cli
{
    /// <summary>
    /// Ctrl+C = หยุดรับงานใหม่ แล้วรองานที่กำลังทำให้เสร็จ (แทนการปิดโปรแกรมทันทีจนไฟล์เสีย)
    /// ใช้แบบ <c>using var cancel = new ConsoleCancellation("...");</c> แล้วส่ง <see cref="Token"/> ให้งาน
    /// </summary>
    public sealed class ConsoleCancellation : IDisposable
    {
        private readonly CancellationTokenSource _source = new();
        private readonly string _message;

        /// <param name="message">ข้อความที่แสดงเมื่อผู้ใช้กด Ctrl+C</param>
        public ConsoleCancellation(string message)
        {
            _message = message;
            Console.CancelKeyPress += OnCancelKeyPress;
        }

        public CancellationToken Token => _source.Token;

        public void Dispose()
        {
            Console.CancelKeyPress -= OnCancelKeyPress;
            _source.Dispose();
        }

        private void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs e)
        {
            e.Cancel = true;
            if (_source.IsCancellationRequested) return;
            AppLog.Warn(_message);
            _source.Cancel();
        }
    }
}
