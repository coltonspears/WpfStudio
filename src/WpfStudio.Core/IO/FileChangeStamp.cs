using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WpfStudio.Core.IO;

/// <summary>
/// When a file last changed in any way, as its volume records it. The last write time can be set back by the program that wrote
/// the file; the change time cannot be with the usual means, and it also moves when another file is renamed over this one. While
/// a stamp stays the same, so does the text that was read after it was taken. Reading it opens the file without reading it.
/// </summary>
public readonly record struct FileChangeStamp(long Changed, long Written)
{
    // Two writes can share a tick of the clock, and a read can fall between them, so a file that has just changed proves nothing yet.
    private static readonly long Settling = TimeSpan.FromSeconds(3).Ticks;

    /// <summary>The file's stamp, or null where none can be trusted: a missing file, another system than Windows, or a volume that is not a local NTFS or ReFS one.</summary>
    public static FileChangeStamp? Of(string path)
    {
        if (!OperatingSystem.IsWindows()) return null;
        using var file = CreateFile(path, FileReadAttributes, FileShare.ReadWrite | FileShare.Delete, 0, FileMode.Open, 0, 0);
        if (file.IsInvalid || !GetFileInformationByHandleEx(file, FileBasicInfo, out var basic, Marshal.SizeOf<BasicInfo>()) || basic.Changed == 0) return null;
        // Only a file on a share answers this question.
        if (GetFileInformationByHandleEx(file, FileRemoteProtocolInfo, new byte[256], 256)) return null;
        var system = new char[16];
        if (!GetVolumeInformationByHandle(file, 0, 0, 0, 0, 0, system, system.Length)) return null;
        return new string(system).TrimEnd('\0') is "NTFS" or "ReFS" ? new(basic.Changed, basic.Written) : null;
    }

    /// <summary>Whether the change is old enough for the stamp to stand for the text read right after it was taken.</summary>
    public bool IsSettled(DateTime takenUtc) => takenUtc.ToFileTimeUtc() - Changed > Settling;

    private const uint FileReadAttributes = 0x80;
    private const int FileBasicInfo = 0;
    private const int FileRemoteProtocolInfo = 13;

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInfo
    {
        public long Created;
        public long Accessed;
        public long Written;
        public long Changed;
        public uint Attributes;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string name, uint access, FileShare share, nint security, FileMode mode, uint flags, nint template);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out BasicInfo info, int size);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, [Out] byte[] info, int size);

    [DllImport("kernel32.dll", EntryPoint = "GetVolumeInformationByHandleW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeInformationByHandle(SafeFileHandle file, nint name, int nameSize, nint serial, nint component, nint flags, [Out] char[] system, int systemSize);
}
