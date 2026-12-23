using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WpfStudio.Hosting;

/// <summary>What Windows lets this process do with another one.</summary>
public enum ProcessReach
{
    /// <summary>It may be read and controlled, as a debugger or a profiler has to.</summary>
    Open,
    /// <summary>Windows refuses: it runs as administrator while this process does not, as another user, or protected.</summary>
    Refused,
    /// <summary>No process has that id.</summary>
    Gone
}

/// <summary>
/// Windows keeps programs that run as administrator apart from those that do not: neither may use the other's pipes, and the
/// lesser one may not open the greater. What comes back then is a bare error code, or one that names something else
/// altogether, so whoever crosses that line asks here for words that say what is wrong and what to do.
/// </summary>
public static class PrivilegeLevel
{
    /// <summary>ERROR_ELEVATION_REQUIRED: the program asks for administrator rights, which only the shell can give it.</summary>
    public const int ElevationRequired = 740;
    private const string Restart = "Close WpfStudio, start it with 'Run as administrator', and try again.";

    /// <summary>Whether this process runs as administrator.</summary>
    public static bool IsElevated => Environment.IsPrivilegedProcess;

    /// <summary>Whether this process may open <paramref name="processId"/> to read and control it.</summary>
    public static ProcessReach Reach(int processId)
    {
        if (!OperatingSystem.IsWindows()) return ProcessReach.Open;
        using var handle = Native.OpenProcess(Native.ReadAndControl, false, processId);
        if (!handle.IsInvalid) return ProcessReach.Open;
        return Marshal.GetLastWin32Error() == Native.InvalidParameter ? ProcessReach.Gone : ProcessReach.Refused;
    }

    /// <summary>Why <paramref name="processId"/> cannot be debugged, profiled or inspected from here, or null when nothing about its rights stands in the way.</summary>
    public static string? WhyOutOfReach(int processId, string? name = null) => Explain(Reach(processId), IsElevated, name is null ? $"process {processId}" : $"{name} ({processId})");

    /// <summary>Why <paramref name="program"/> did not start, when <paramref name="error"/> is Windows asking for administrator rights; otherwise null.</summary>
    public static string? WhyNotStarted(int error, string program) => error == ElevationRequired ? NeedsAdministrator(Path.GetFileName(program)) : null;

    /// <summary>The same as <see cref="WhyNotStarted(int, string)"/>, for a failed start.</summary>
    public static string? WhyNotStarted(Exception failure, string program) => failure is Win32Exception { NativeErrorCode: var error } ? WhyNotStarted(error, program) : null;

    internal static string? Explain(ProcessReach reach, bool elevated, string target) => reach switch
    {
        ProcessReach.Refused when elevated => $"Windows does not let WpfStudio open {target}, even as administrator: it is a protected process, or belongs to another user.",
        ProcessReach.Refused => $"Windows does not let WpfStudio open {target}: it runs as administrator or as another user, and WpfStudio does not. {Restart}",
        ProcessReach.Gone => $"{char.ToUpperInvariant(target[0])}{target[1..]} is not running any more.",
        _ => null
    };

    internal static string NeedsAdministrator(string program) =>
        $"{program} asks for administrator rights, and WpfStudio is not running as administrator. {Restart}";

    /// <summary>What to say when the pipe between WpfStudio and a worker it started is refused.</summary>
    internal static string PipeRefused(bool elevated, bool? workerElevated)
    {
        var sides = workerElevated is { } worker && worker != elevated
            ? $"WpfStudio runs {Words(elevated)} and its worker {Words(worker)}"
            : $"WpfStudio runs {Words(elevated)}, and the worker's pipe belongs to another user or privilege level";
        return $"Windows refused the connection to the worker: {sides}. Check that neither WpfStudio nor dotnet.exe has 'Run this program as an administrator' set on the Compatibility page of its properties, then start WpfStudio again.";
    }

    private static string Words(bool elevated) => elevated ? "as administrator" : "without administrator rights";

    /// <summary>Whether a process runs as administrator, or null when Windows does not say.</summary>
    internal static bool? IsProcessElevated(SafeProcessHandle process)
    {
        if (!OperatingSystem.IsWindows() || !Native.OpenProcessToken(process, Native.TokenQuery, out var token)) return null;
        using (token) return Native.GetTokenInformation(token, Native.TokenElevation, out var elevated, sizeof(int), out _) ? elevated != 0 : null;
    }

    private static class Native
    {
        /// <summary>PROCESS_VM_READ, PROCESS_VM_OPERATION and PROCESS_QUERY_INFORMATION.</summary>
        public const int ReadAndControl = 0x0010 | 0x0008 | 0x0400;
        public const int InvalidParameter = 87;
        public const int TokenQuery = 0x0008;
        public const int TokenElevation = 20;

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern SafeProcessHandle OpenProcess(int access, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool OpenProcessToken(SafeProcessHandle process, int access, out SafeAccessTokenHandle token);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetTokenInformation(SafeAccessTokenHandle token, int information, out int value, int length, out int needed);
    }
}
