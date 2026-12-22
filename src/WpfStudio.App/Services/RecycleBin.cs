using System.IO;
using System.Runtime.InteropServices;

namespace WpfStudio.App.Services;

/// <summary>Where Solution Explorer's Delete sends files: somewhere the user can get them back from.</summary>
public interface IRecycleBin
{
    /// <summary>
    /// Moves the files and folders to the Recycle Bin. Where a drive has none, Windows itself asks before deleting
    /// for good. False when the user said no there, or when nothing could be moved; <paramref name="error"/> says why.
    /// </summary>
    bool TryRecycle(IReadOnlyList<string> paths, out string? error);
}

/// <summary>The Windows shell's own delete, the one File Explorer uses, with undo allowed so items land in the Recycle Bin.</summary>
public sealed class ShellRecycleBin : IRecycleBin
{
    public bool TryRecycle(IReadOnlyList<string> paths, out string? error)
    {
        error = null;
        if (paths.Count == 0) return true;
        // The shell takes a list of paths each ended by a null character, with one more null after the last.
        var from = string.Concat(paths.Select(path => Path.GetFullPath(path) + '\0')) + '\0';
        var operation = new NativeMethods.ShFileOperation
        {
            Function = NativeMethods.FoDelete,
            From = from,
            // Allow undo: to the Recycle Bin. No confirmation: Solution Explorer asked already. Nuke warning: where there is
            // no Recycle Bin, as on many network drives, the shell asks before it deletes for good. A long delete shows the shell's progress.
            Flags = NativeMethods.FofAllowUndo | NativeMethods.FofNoConfirmation | NativeMethods.FofWantNukeWarning
        };
        var result = NativeMethods.SHFileOperation(ref operation);
        if (operation.AnyOperationsAborted)
        {
            error = "The delete was cancelled. Nothing more was deleted.";
            return false;
        }
        if (result != 0)
        {
            error = $"Windows could not move the items to the Recycle Bin (error 0x{result:X}). Close programs that use them and try again.";
            return false;
        }
        return true;
    }

    private static class NativeMethods
    {
        internal const uint FoDelete = 0x0003;
        internal const ushort FofNoConfirmation = 0x0010, FofAllowUndo = 0x0040, FofWantNukeWarning = 0x4000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct ShFileOperation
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
        internal static extern int SHFileOperation(ref ShFileOperation operation);
    }
}
