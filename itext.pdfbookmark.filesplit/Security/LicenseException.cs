namespace itext.pdfbookmark.filesplit.Security
{
    /// <summary>license ติดตั้ง/ถอดรหัส/โหลดไม่ได้ (โปรแกรมคืน exit code 3)</summary>
    public sealed class LicenseException : Exception
    {
        public LicenseException()
        {
        }

        public LicenseException(string message) : base(message)
        {
        }

        public LicenseException(string message, Exception? innerException) : base(message, innerException)
        {
        }
    }
}
