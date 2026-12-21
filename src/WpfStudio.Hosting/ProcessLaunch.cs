using System.ComponentModel;
using System.Diagnostics;

namespace WpfStudio.Hosting;

/// <summary>What every process the studio launches has in common, whatever it then talks over.</summary>
public static class ProcessLaunch
{
    /// <summary>Start info for a windowless child with redirected output. A managed .dll runs through the dotnet host, an executable directly.</summary>
    public static ProcessStartInfo Create(string program, string workingDirectory, IEnumerable<string> arguments, string? dotNetPath = null)
    {
        var managed = program.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
        var start = new ProcessStartInfo(managed ? dotNetPath ?? "dotnet" : program)
        {
            WorkingDirectory = workingDirectory, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        if (managed) start.ArgumentList.Add(program);
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return start;
    }

    /// <summary>
    /// Waits until a process has really ended. <see cref="Process.WaitForExitAsync"/> takes a process for ended as soon as its
    /// exit code is set, which a kill does at once, while the system is still taking the process down and its handles stay
    /// open, its working directory among them, so a folder it ran in cannot be deleted yet. Its handle is signalled only once
    /// that is over, and <see cref="Process.WaitForExit(TimeSpan)"/> waits for that.
    /// </summary>
    /// <returns>Whether it ended within <paramref name="timeout"/>. Never throws.</returns>
    public static async Task<bool> WaitForEndAsync(Process process, TimeSpan timeout)
    {
        try
        {
            // It holds a pool thread while it waits: after a kill only for milliseconds, and for a grace period only while a
            // worker is closed.
            return await Task.Run(() => process.WaitForExit(timeout)).ConfigureAwait(false);
        }
        // Disposed by a concurrent stop, or never started: nothing is left to wait for.
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            return true;
        }
    }

    /// <summary>Ends a process without throwing: callers run this inside their own cleanup, which must finish.</summary>
    public static void TryKill(Process process, bool entireProcessTree = false)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree); }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or AggregateException) { /* Already gone, or exiting on its own. */ }
    }
}
