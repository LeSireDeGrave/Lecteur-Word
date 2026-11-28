using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace LecteurWord.DocxCore;
internal static class InputFile
{
    // Nonblocking open prevents a hostile FIFO path from hanging before cancellation can be checked.
    // NOFOLLOW also rejects symbolic sources.
    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
    public static FileStream Read(string path)
    {
        if (OperatingSystem.IsWindows()) return ReadWindows(path);
        if (!OperatingSystem.IsLinux()) return new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
        int fd = Open(path, 0x800 | 0x20000 | 0x80000); // O_RDONLY | O_NONBLOCK | O_NOFOLLOW | O_CLOEXEC
        if (fd < 0) throw new IOException("Input open refused.");
        var handle = new SafeFileHandle((IntPtr)fd, true);
        try
        {
            var stream = new FileStream(handle, FileAccess.Read, 65536);
            if (!stream.CanSeek) { stream.Dispose(); throw new IOException("Seekable input required."); }
            return stream;
        }
        catch { handle.Dispose(); throw; }
    }

    internal static FileStream ReadWindowsDocument(string path,out bool shared)
    {
        return ReadWindows(path,true,out shared);
    }

    static FileStream ReadWindows(string path)=>ReadWindows(path,false,out _);

    static FileStream ReadWindows(string path,bool allowWriter,out bool shared)
    {
        shared=false;
        string fullPath = Path.GetFullPath(path);
        string dosPath = fullPath.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + fullPath[8..]
            : fullPath.StartsWith(@"\\?\", StringComparison.Ordinal) ? fullPath[4..] : fullPath;
        if (dosPath.StartsWith(@"\\", StringComparison.Ordinal))
        {
            string[] parts = dosPath[2..].Split('\\', 3);
            if (parts.Length != 3 || parts[0] is "." or "?" ||
                parts[1].Equals("pipe", StringComparison.OrdinalIgnoreCase) ||
                parts[1].Equals("mailslot", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Input device path refused.");
        }
        else if (dosPath.Length < 4 || !char.IsAsciiLetter(dosPath[0]) || dosPath[1] != ':' || dosPath[2] != '\\')
            throw new IOException("Input file path required.");

        const uint genericRead = 0x80000000, openExisting = 3;
        const uint openReparsePoint = 0x00200000, sequentialScan = 0x08000000;
        const uint fileTypeDisk = 1;
        const int fileAttributeTagInfo = 9;
        const uint tagSymbolicLink = 0xA000000C, tagMountPoint = 0xA0000003;
        var handle = CreateFile(fullPath, genericRead, FileShare.Read, IntPtr.Zero, openExisting,
            openReparsePoint | sequentialScan, IntPtr.Zero);
        if(handle.IsInvalid&&allowWriter&&Marshal.GetLastWin32Error()==32)
        {
            handle.Dispose();
            handle=CreateFile(fullPath,genericRead,FileShare.ReadWrite,IntPtr.Zero,openExisting,
                openReparsePoint|sequentialScan,IntPtr.Zero);
            shared=true;
        }
        try
        {
            if (handle.IsInvalid || GetFileType(handle) != fileTypeDisk ||
                !GetFileInformationByHandleEx(handle, fileAttributeTagInfo, out var info, 8) ||
                (info.Attributes & FileAttributes.Directory) != 0 || info.Tag is tagSymbolicLink or tagMountPoint)
                throw new IOException("Seekable, non-symbolic input required.");
            return new FileStream(handle, FileAccess.Read, 65536);
        }
        catch { handle.Dispose(); throw; }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WindowsFileAttributes
    {
        internal FileAttributes Attributes;
        internal uint Tag;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    static extern SafeFileHandle CreateFile(string path, uint access, FileShare sharing, IntPtr security,
        uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll")]
    static extern uint GetFileType(SafeFileHandle file);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass,
        out WindowsFileAttributes info, uint size);
}
