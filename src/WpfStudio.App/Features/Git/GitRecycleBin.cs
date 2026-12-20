using System.IO;
using System.Runtime.InteropServices;

namespace WpfStudio.App.Features.Git;

/// <summary>Where Discard puts working files that Git cannot restore (untracked and newly added ones). Never a bare delete.</summary>
public interface IGitRecycleBin
{
    /// <summary>How the confirmation names the place, such as "the Recycle Bin".</summary>
    string Name { get; }
    /// <summary>Moves the file or folder there; throws when it could not, leaving it where it was.</summary>
    void Recycle(string path);
}

/// <summary>The Windows Recycle Bin, through the shell's own file operation, so Explorer can restore what Discard removed.</summary>
public sealed class WindowsRecycleBin : IGitRecycleBin
{
    public static WindowsRecycleBin Instance { get; } = new();
    public string Name => "the Recycle Bin";

    public void Recycle(string path)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("This system has no Recycle Bin, so WpfStudio keeps the file.");
        var full = Path.GetFullPath(path);
        if (!File.Exists(full) && !Directory.Exists(full)) return;
        var operation = new NativeMethods.FileOperation
        {
            Function = NativeMethods.FoDelete,
            // The list ends with an extra NUL.
            From = full + "\0\0",
            // Undo sends it to the Recycle Bin. A drive without one gets the shell's warning before anything is destroyed.
            Flags = NativeMethods.FofAllowUndo | NativeMethods.FofNoConfirmation | NativeMethods.FofSilent | NativeMethods.FofNoErrorUi | NativeMethods.FofWantNukeWarning
        };
        var result = NativeMethods.SHFileOperation(ref operation);
        if (result != 0 || operation.AnyOperationsAborted) throw new IOException($"{Path.GetFileName(full)} could not be moved to the Recycle Bin (error {result}). It was kept.");
        if (File.Exists(full) || Directory.Exists(full)) throw new IOException($"{Path.GetFileName(full)} is still in place; it was kept.");
    }

    private static class NativeMethods
    {
        public const uint FoDelete = 3;
        public const ushort FofSilent = 0x0004, FofNoConfirmation = 0x0010, FofAllowUndo = 0x0040, FofNoErrorUi = 0x0400, FofWantNukeWarning = 0x4000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct FileOperation
        {
            public nint Window;
            public uint Function;

            [MarshalAs(UnmanagedType.LPWStr)]
            public string From;

            [MarshalAs(UnmanagedType.LPWStr)]
            public string? To;

            public ushort Flags;

            [MarshalAs(UnmanagedType.Bool)]
            public bool AnyOperationsAborted;

            public nint NameMappings;

            [MarshalAs(UnmanagedType.LPWStr)]
            public string? ProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
        public static extern int SHFileOperation(ref FileOperation operation);
    }
}
