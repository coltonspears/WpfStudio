using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WpfStudio.Contracts;

/// <summary>
/// Ends programs so that what they held is free once the call completes: the files they had open, and the folder they ran
/// in, which can be neither deleted nor moved while one of them is still there.
/// </summary>
public static class ProcessEnding
{
    /// <summary>A killed process needs no time of its own to end, so this is only a bound for one the system cannot end.</summary>
    public static readonly TimeSpan KillWait = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Waits until a process has really ended. <see cref="Process.WaitForExitAsync"/> takes a process for ended as soon as its
    /// exit code is set, which a kill does at once, while the system is still taking the process down and its handles stay
    /// open, its working directory among them. Its handle is signalled only once that is over, and
    /// <see cref="Process.WaitForExit(TimeSpan)"/> waits for that.
    /// </summary>
    /// <returns>Whether it ended within <paramref name="timeout"/>. Never throws.</returns>
    // It holds a pool thread while it waits: after a kill only for milliseconds, and for a grace period only while a worker is closed.
    public static Task<bool> WaitAsync(Process process, TimeSpan timeout) => Task.Run(() => Wait(process, timeout));

    /// <summary>
    /// Ends a process and everything it started, and waits until all of them have really ended. The root alone is not
    /// enough: git on Windows is a small program that runs the real one, and <c>dotnet run</c> starts the application, and
    /// each of those has the same working directory.
    /// </summary>
    /// <param name="timeout">How long to wait after the kill; <see cref="KillWait"/> when null.</param>
    /// <returns>Whether all of them ended in time. Never throws: callers run this inside their own cleanup, which must finish.</returns>
    /// <remarks>The kill is made before this returns; only the wait is left to the task.</remarks>
    public static Task<bool> KillTreeAsync(Process process, TimeSpan? timeout = null)
    {
        var wait = timeout ?? KillWait;
        // Found before the kill, which leaves no way from the root to them once those between have ended.
        var descendants = Descendants.Of(process);
        // What a process that ended by itself left running is not part of the kill, so it is not waited for either.
        if (!TryKill(process, entireProcessTree: true))
        {
            descendants.Dispose();
            return WaitAsync(process, wait);
        }
        // One started while the kill was going through the tree was ended by it as well.
        descendants.Find();
        return Task.Run(() =>
        {
            using (descendants)
            {
                var clock = Stopwatch.StartNew();
                var ended = Wait(process, wait);
                return descendants.Wait(clock, wait) && ended;
            }
        });
    }

    /// <summary>Asks the system to end a process, or with <paramref name="entireProcessTree"/> everything it started too, without waiting or throwing.</summary>
    /// <returns>Whether it was still running.</returns>
    public static bool TryKill(Process process, bool entireProcessTree = false)
    {
        try
        {
            if (process.HasExited) return false;
            process.Kill(entireProcessTree);
            return true;
        }
        // Already gone, exiting on its own, or one of the tree may not be ended by this user.
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or AggregateException or NotSupportedException)
        {
            return exception is AggregateException;
        }
    }

    private static bool Wait(Process process, TimeSpan timeout)
    {
        try
        {
            return process.WaitForExit(timeout);
        }
        // Disposed by a concurrent stop, or never started: nothing is left to wait for.
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            return true;
        }
    }

    /// <summary>The processes started by one process, by those, and so on, each held by a handle that says when it has ended.</summary>
    private sealed class Descendants : IDisposable
    {
        private readonly Dictionary<int, long> _started = [];
        private readonly List<SafeProcessHandle> _handles = [];

        public static Descendants Of(Process root)
        {
            var descendants = new Descendants();
            if (!OperatingSystem.IsWindows()) return descendants;
            try
            {
                descendants._started[root.Id] = root.StartTime.ToFileTimeUtc();
            }
            catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
            {
                return descendants;
            }
            descendants.Find();
            return descendants;
        }

        public void Find()
        {
            if (_started.Count == 0) return;
            var running = Native.Processes();
            // A child can be listed before its parent, so the list is gone through until nothing is added.
            for (var found = true; found;)
            {
                found = false;
                foreach (var (id, parent) in running)
                    if (!_started.ContainsKey(id) && _started.TryGetValue(parent, out var parentStarted)) found |= Add(id, parentStarted);
            }
        }

        private bool Add(int id, long parentStarted)
        {
            var handle = Native.OpenProcess(Native.Synchronize | Native.QueryLimitedInformation, false, id);
            // A process keeps its parent's id after the parent has ended, and the id can then belong to a newer process.
            if (handle.IsInvalid || !Native.GetProcessTimes(handle, out var started, out _, out _, out _) || started < parentStarted)
            {
                handle.Dispose();
                return false;
            }
            _started[id] = started;
            _handles.Add(handle);
            return true;
        }

        public bool Wait(Stopwatch clock, TimeSpan timeout)
        {
            foreach (var handle in _handles)
            {
                var left = Math.Max(0, (timeout - clock.Elapsed).TotalMilliseconds);
                if (Native.WaitForSingleObject(handle, (uint)left) != 0) return false;
            }
            return true;
        }

        public void Dispose()
        {
            foreach (var handle in _handles) handle.Dispose();
        }
    }

    private static class Native
    {
        public const int Synchronize = 0x00100000;
        public const int QueryLimitedInformation = 0x1000;
        private const uint SnapshotOfProcesses = 0x2;

        /// <summary>Every process with the id of the one that started it; empty when the system does not say.</summary>
        public static List<(int Id, int Parent)> Processes()
        {
            var processes = new List<(int, int)>();
            using var snapshot = CreateToolhelp32Snapshot(SnapshotOfProcesses, 0);
            if (snapshot.IsInvalid) return processes;
            var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
            for (var more = Process32First(snapshot, ref entry); more; more = Process32Next(snapshot, ref entry))
                processes.Add(((int)entry.ProcessId, (int)entry.ParentProcessId));
            return processes;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct ProcessEntry
        {
            public uint Size;
            public uint Usage;
            public uint ProcessId;
            public nint DefaultHeapId;
            public uint ModuleId;
            public uint Threads;
            public uint ParentProcessId;
            public int BasePriority;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string ExecutableFile;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint processId);

        [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool Process32First(SafeFileHandle snapshot, ref ProcessEntry entry);

        [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool Process32Next(SafeFileHandle snapshot, ref ProcessEntry entry);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern SafeProcessHandle OpenProcess(int access, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetProcessTimes(SafeProcessHandle process, out long created, out long exited, out long kernel, out long user);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);
    }
}
