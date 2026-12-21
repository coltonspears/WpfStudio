using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Names the processes that work in a folder. Windows only says that a folder cannot be deleted "because it is being used by
/// another process", which on a build machine is all that is left to go by once the run is over.
/// </summary>
internal static class FolderHolders
{
    /// <summary>One line for each process whose working directory is <paramref name="folder"/> or below it.</summary>
    public static string Describe(string folder)
    {
        var holders = new StringBuilder();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (Read(process.Id) is not { } start || !start.Folder.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) continue;
                    holders.AppendLine().Append(process.ProcessName).Append(' ').Append(process.Id).Append(", started ")
                        .Append(process.StartTime.ToString("HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture)).Append(": ").Append(start.CommandLine);
                }
                // It ended meanwhile, or belongs to someone else.
                catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }
        return holders.Length == 0 ? " No process works in it now." : " These work in it now:" + holders;
    }

    /// <summary>The working directory and command line a 64-bit process was given, which it keeps in its own memory; null when they cannot be read.</summary>
    private static (string Folder, string CommandLine)? Read(int id)
    {
        if (!Environment.Is64BitProcess) return null;
        var process = OpenProcess(QueryInformation | ReadMemory, false, id);
        if (process == 0) return null;
        try
        {
            var information = new BasicInformation();
            if (NtQueryInformationProcess(process, 0, ref information, Marshal.SizeOf<BasicInformation>(), out _) != 0) return null;
            var pointer = new byte[8];
            if (!ReadProcessMemory(process, information.Environment + 0x20, pointer, pointer.Length, out _)) return null;
            var parameters = (nint)BitConverter.ToInt64(pointer);
            return parameters == 0 ? null : (Text(process, parameters + 0x38), Text(process, parameters + 0x70));
        }
        finally
        {
            _ = CloseHandle(process);
        }
    }

    private static string Text(nint process, nint address)
    {
        // A UNICODE_STRING: its length in bytes, and at 8 the address of its characters.
        var header = new byte[16];
        if (!ReadProcessMemory(process, address, header, header.Length, out _)) return "";
        var characters = new byte[BitConverter.ToUInt16(header, 0)];
        return ReadProcessMemory(process, (nint)BitConverter.ToInt64(header, 8), characters, characters.Length, out _) ? Encoding.Unicode.GetString(characters) : "";
    }

    private const int QueryInformation = 0x0400;
    private const int ReadMemory = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInformation
    {
        public nint ExitStatus;
        public nint Environment;
        public nint AffinityMask;
        public nint BasePriority;
        public nint Id;
        public nint ParentId;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(nint process, int kind, ref BasicInformation information, int size, out int returned);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(int access, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadProcessMemory(nint process, nint address, byte[] buffer, nint size, out nint read);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
}
