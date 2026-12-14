using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf
{
    /// <summary>สิ่งที่ทำกับไฟล์ต้นฉบับหลังแยกสำเร็จครบ (--delete-source / --move-source-to)</summary>
    /// <param name="DeleteSource">ส่งต้นฉบับเข้า Recycle Bin</param>
    /// <param name="MoveFolder">ย้ายต้นฉบับไปโฟลเดอร์นี้ (คงโครงโฟลเดอร์ย่อยเดิม)</param>
    public sealed record SourceDisposalSettings(bool DeleteSource, string? MoveFolder)
    {
        public static SourceDisposalSettings None { get; } = new(false, null);

        public bool IsActive => DeleteSource || MoveFolder != null;

        /// <summary>คำอธิบายสำหรับ log เช่น "ย้ายไป D:\done"</summary>
        public string Describe()
        {
            if (MoveFolder != null) return Msg.F("Disposal_MoveTo", MoveFolder);
            return Msg.Get(DeleteSource ? "Disposal_Recycle" : "Disposal_Keep");
        }
    }

    /// <summary>ผลการลบ/ย้ายต้นฉบับ — Message = path ปลายทาง (ย้าย) หรือข้อความ error</summary>
    public sealed record SourceDisposalResult(bool Succeeded, string Message);

    /// <summary>ถังขยะของระบบ — แยกเป็น interface เพื่อให้เทสต์ไม่ต้องส่งไฟล์เข้า Recycle Bin จริง</summary>
    public interface IRecycleBin
    {
        /// <summary>true เมื่อ path อยู่บน drive ที่มี Recycle Bin (กู้คืนได้)</summary>
        bool IsSupported(string path);

        /// <summary>ส่งไฟล์เข้า Recycle Bin — true เมื่อสำเร็จ</summary>
        bool Send(string path);
    }

    /// <summary>
    /// ลบหรือย้ายไฟล์ต้นฉบับหลังแยกเสร็จ — ผู้เรียกต้องเรียกเฉพาะต้นฉบับที่แยกสำเร็จครบทุกไฟล์
    /// ความผิดพลาดไม่ throw แต่คืนเป็นผลลัพธ์ (ต้นฉบับยังอยู่ที่เดิม รันซ้ำได้)
    /// </summary>
    public static class SourceDisposal
    {
        private const int MaxRenameAttempts = 10_000;

        /// <summary>ทำตาม settings กับต้นฉบับ 1 ไฟล์</summary>
        /// <param name="source">ต้นฉบับ (RelativeFolder ใช้สร้างโครงโฟลเดอร์ย่อยตอนย้าย)</param>
        /// <param name="settings">ลบ หรือ ย้าย</param>
        /// <param name="recycleBin">null = Recycle Bin ของ Windows</param>
        public static SourceDisposalResult Apply(SplitSource source, SourceDisposalSettings settings, IRecycleBin? recycleBin = null)
        {
            if (settings.MoveFolder is { } moveRoot) return Move(source, moveRoot);
            if (settings.DeleteSource) return Delete(source.File, recycleBin ?? WindowsRecycleBin.Instance);
            return new SourceDisposalResult(true, source.File);
        }

        private static SourceDisposalResult Move(SplitSource source, string moveRoot)
        {
            try
            {
                string folder = Path.Combine(moveRoot, source.RelativeFolder);
                Directory.CreateDirectory(folder);
                string target = MoveToFreeName(source.File, Path.Combine(folder, Path.GetFileName(source.File)));
                AppLog.Info(Msg.F("Disposal_Moved", target));
                return new SourceDisposalResult(true, target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Warn(Msg.F("Disposal_MoveFailed", source.File, ex.Message));
                return new SourceDisposalResult(false, ex.Message);
            }
        }

        /// <summary>ย้ายไปชื่อเดิม ถ้ามีไฟล์อยู่แล้วเติม _2, _3 ... (ไม่เขียนทับของเดิม)</summary>
        internal static string MoveToFreeName(string file, string target)
        {
            string folder = Path.GetDirectoryName(target) ?? ".";
            string stem = Path.GetFileNameWithoutExtension(target);
            string extension = Path.GetExtension(target);

            string candidate = target;
            for (int n = 2; n <= MaxRenameAttempts; n++)
            {
                if (TryMove(file, candidate)) return candidate;
                candidate = Path.Combine(folder, $"{stem}_{n}{extension}");
            }
            throw new IOException(Msg.F("Disposal_NoFreeName", folder, MaxRenameAttempts));
        }

        private static bool TryMove(string file, string candidate)
        {
            if (File.Exists(candidate) || Directory.Exists(candidate)) return false;
            try
            {
                File.Move(file, candidate, overwrite: false);
                return true;
            }
            catch (IOException) when (File.Exists(candidate))
            {
                return false;   // มีไฟล์ชื่อนี้ถูกสร้างระหว่างตรวจกับย้าย → ลองชื่อถัดไป
            }
        }

        private static SourceDisposalResult Delete(string file, IRecycleBin recycleBin)
        {
            if (!recycleBin.IsSupported(file))
            {
                string reason = Msg.Get("Disposal_NoRecycleBin");
                AppLog.Warn(Msg.F("Disposal_NotDeleted", file, reason));
                return new SourceDisposalResult(false, reason);
            }

            if (recycleBin.Send(file) && !File.Exists(file))
            {
                AppLog.Info(Msg.F("Disposal_Recycled", file));
                return new SourceDisposalResult(true, file);
            }

            AppLog.Warn(Msg.F("Disposal_RecycleFailedLog", file));
            return new SourceDisposalResult(false, Msg.Get("Disposal_RecycleFailed"));
        }
    }

    /// <summary>Recycle Bin ของ Windows ผ่าน SHFileOperation (FOF_ALLOWUNDO) แบบไม่มีหน้าต่าง/คำถามใดๆ</summary>
    internal sealed class WindowsRecycleBin : IRecycleBin
    {
        public static WindowsRecycleBin Instance { get; } = new();

        private WindowsRecycleBin()
        {
        }

        /// <summary>
        /// เฉพาะ drive ภายในเครื่อง (Fixed) — drive network/UNC/removable ไม่มี Recycle Bin
        /// และ SHFileOperation จะลบถาวรแทนโดยไม่ถาม จึงต้องตรวจก่อนเสมอ
        /// </summary>
        public bool IsSupported(string path)
        {
            if (!OperatingSystem.IsWindows()) return false;

            string full = Path.GetFullPath(path);
            if (full.StartsWith(@"\\", StringComparison.Ordinal)) return false;

            string? root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root)) return false;

            try
            {
                return new DriveInfo(root).DriveType == DriveType.Fixed;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        public bool Send(string path) =>
            OperatingSystem.IsWindows() && NativeMethods.SendToRecycleBin(Path.GetFullPath(path));
    }

    [SupportedOSPlatform("windows")]
    internal static partial class NativeMethods
    {
        private const uint FoDelete = 0x0003;
        private const ushort FofSilent = 0x0004;
        private const ushort FofNoConfirmation = 0x0010;
        private const ushort FofAllowUndo = 0x0040;
        private const ushort FofNoErrorUi = 0x0400;

        /// <summary>SHFILEOPSTRUCTW แบบ blittable (string เป็น pointer ที่จองเอง) เพื่อให้ LibraryImport สร้าง marshalling ตอน compile</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct ShFileOpStruct
        {
            internal IntPtr Hwnd;
            internal uint Func;
            internal IntPtr From;
            internal IntPtr To;
            internal ushort Flags;
            internal int AnyOperationsAborted;
            internal IntPtr NameMappings;
            internal IntPtr ProgressTitle;
        }

        [LibraryImport("shell32.dll", EntryPoint = "SHFileOperationW")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static partial int SHFileOperation(ref ShFileOpStruct fileOp);

        /// <summary>ส่งไฟล์เข้า Recycle Bin โดยไม่แสดง UI (path ต้องเป็น path เต็ม)</summary>
        internal static bool SendToRecycleBin(string fullPath)
        {
            // pFrom ต้องจบด้วย \0 สองตัว: ตัวหนึ่งจากที่เติมเอง อีกตัวจาก StringToHGlobalUni
            IntPtr from = Marshal.StringToHGlobalUni(fullPath + "\0");
            try
            {
                var operation = new ShFileOpStruct
                {
                    Func = FoDelete,
                    From = from,
                    Flags = FofAllowUndo | FofNoConfirmation | FofNoErrorUi | FofSilent,
                };
                return SHFileOperation(ref operation) == 0 && operation.AnyOperationsAborted == 0;
            }
            finally
            {
                Marshal.FreeHGlobal(from);
            }
        }
    }
}
