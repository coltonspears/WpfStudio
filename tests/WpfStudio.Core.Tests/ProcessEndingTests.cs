using System.Diagnostics;
using System.Globalization;
using WpfStudio.Contracts;

namespace WpfStudio.Core.Tests;

public sealed class ProcessEndingTests
{
    /// <summary>
    /// A command prompt that runs PowerShell, both in the same folder. PowerShell is made slow to end: it may use only the first
    /// processor, at the lowest priority, while another program keeps that processor busy. Killed, it then stays for a while,
    /// as a child does for a moment on a busy machine, when the command prompt is long gone.
    /// </summary>
    [Fact]
    public async Task KillingATreeWaitsForTheChildrenToLetGoOfTheirFolder()
    {
        if (!OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory("wpfstudio-tree-").FullName;
        using var busy = Start(Path.GetTempPath(), "/d /c for /l %i in () do @rem");
        using var outer = Start(folder, "/d /c powershell.exe -NoProfile -NonInteractive -Command \"$PID; Start-Sleep -Seconds 120\"");
        try
        {
            var id = await outer.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60));
            using var inner = Process.GetProcessById(int.Parse(id!, CultureInfo.InvariantCulture));
            busy.ProcessorAffinity = 1;
            busy.PriorityClass = ProcessPriorityClass.AboveNormal;
            inner.ProcessorAffinity = 1;
            inner.PriorityClass = ProcessPriorityClass.Idle;

            var killing = ProcessEnding.KillTreeAsync(outer, TimeSpan.FromSeconds(60));
            // Long enough to show that the kill waits; then the processor is given back, so that PowerShell can end.
            if (await Task.WhenAny(killing, Task.Delay(TimeSpan.FromSeconds(1))) != killing) ProcessEnding.TryKill(busy);

            Assert.True(await killing);
            Assert.True(inner.WaitForExit(0), "The inner program was still there.");
            Directory.Delete(folder);
        }
        finally
        {
            await ProcessEnding.KillTreeAsync(busy);
            await ProcessEnding.KillTreeAsync(outer);
        }
    }

    /// <summary>A command prompt that starts PowerShell and ends at once, as a language worker does when its connection closes.</summary>
    [Fact]
    public async Task WhatAnEndedProcessLeftRunningIsEndedOnlyWhenAsked()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var ended = Start(Path.GetTempPath(), "/d /c start /b powershell.exe -NoProfile -NonInteractive -Command \"$PID; Start-Sleep -Seconds 120\"");
        var id = await ended.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60));
        using var left = Process.GetProcessById(int.Parse(id!, CultureInfo.InvariantCulture));
        await ended.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));

        Assert.True(await ProcessEnding.KillTreeAsync(ended));
        Assert.False(left.HasExited);

        Assert.True(await ProcessEnding.KillTreeAsync(ended, leftovers: true));
        Assert.True(left.WaitForExit(0));
    }

    /// <summary>WpfStudio may end right after it cancels what is running, so the kill cannot be left to another thread.</summary>
    [Fact]
    public async Task CancellingKillsTheProcessBeforeTheCallReturns()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var stop = new CancellationTokenSource();
        using var running = Start(Path.GetTempPath(), "/d /k echo ready");
        using var cancellation = new ProcessCancellation(running, stop.Token);

#pragma warning disable CA1849, VSTHRD103 // The call that cancels is what is tested.
        stop.Cancel();
#pragma warning restore CA1849, VSTHRD103

        Assert.True(running.HasExited);
        Assert.True(await cancellation.EndAsync());
    }

    [Fact]
    public async Task AProcessThatHasEndedIsNotWaitedFor()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var ended = Start(Path.GetTempPath(), "/d /c exit 3");
        await ended.WaitForExitAsync();

        Assert.True(await ProcessEnding.KillTreeAsync(ended));
        Assert.False(ProcessEnding.TryKill(ended, entireProcessTree: true));
        Assert.Equal(3, ended.ExitCode);
    }

    [Fact]
    public async Task AProcessThatDoesNotEndIsReportedAfterTheTimeout()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var running = Start(Path.GetTempPath(), "/d /k echo ready");
        try
        {
            Assert.False(await ProcessEnding.WaitAsync(running, TimeSpan.FromMilliseconds(50)));
        }
        finally
        {
            Assert.True(await ProcessEnding.KillTreeAsync(running));
        }
    }

    private static Process Start(string folder, string arguments) =>
        Process.Start(new ProcessStartInfo("cmd.exe", arguments)
        {
            WorkingDirectory = folder,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        })!;
}
