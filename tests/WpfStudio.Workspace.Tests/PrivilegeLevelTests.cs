using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using WpfStudio.Hosting;

namespace WpfStudio.Workspace.Tests;

/// <summary>What is said when WpfStudio, a worker or a target runs at another privilege level than the rest.</summary>
[SupportedOSPlatform("windows")]
public sealed class PrivilegeLevelTests : IDisposable
{
    private const string RuntimeAccessViolation = "Attempted to read or write protected memory. This is often an indication that other memory is corrupt.";
    private readonly string _directory = Directory.CreateTempSubdirectory("WpfStudio-Privilege-").FullName;

    /// <summary>A batch file stands in for a worker.</summary>
    private string Worker(string body)
    {
        var path = Path.Combine(_directory, "worker-" + Guid.NewGuid().ToString("N") + ".cmd");
        File.WriteAllText(path, "@echo off\r\n" + body + "\r\n");
        return path;
    }

    public void Dispose()
    {
        try { Directory.Delete(_directory, true); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    [Fact]
    public async Task ARefusedPipeIsExplainedByPrivilegeAndNamesTheRemedy()
    {
        var pipeName = "wpfstudio-test-" + Guid.NewGuid().ToString("N");
        // Only the system may use this pipe, as only administrators may use the pipe of a program that runs as administrator.
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        await using var server = NamedPipeServerStreamAcl.Create(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
        using var worker = new WorkerProcessHost(new(Worker("ping -n 120 127.0.0.1 > nul"), pipeName, TimeSpan.FromSeconds(30)) { KillProcessTree = true });
        worker.Start();

        var failure = await Assert.ThrowsAsync<WorkerConnectionException>(() => worker.ConnectAsync(CancellationToken.None));

        Assert.Contains("refused the connection to the worker", failure.Message);
        Assert.Contains(PrivilegeLevel.IsElevated ? "WpfStudio runs as administrator" : "WpfStudio runs without administrator rights", failure.Message);
        Assert.IsType<UnauthorizedAccessException>(failure.InnerException);
        Assert.Null(failure.ExitCode);
    }

    [Fact]
    public async Task ACrashedWorkerSaysWhatItsExitCodeMeansAndNotThatMemoryIsCorrupt()
    {
        using var worker = new WorkerProcessHost(new(Worker($"echo Fatal error. System.AccessViolationException: {RuntimeAccessViolation} 1>&2\r\nexit -1073741819"), "wpfstudio-test-" + Guid.NewGuid().ToString("N"), TimeSpan.FromMinutes(2)));
        worker.Start();

        var failure = await Assert.ThrowsAsync<WorkerConnectionException>(() => worker.ConnectAsync(CancellationToken.None));

        Assert.Equal(-1073741819, failure.ExitCode);
        Assert.Contains("0xC0000005", failure.Message);
        Assert.Contains("access violation", failure.Message);
        Assert.Contains("System.AccessViolationException", failure.ErrorTail);
        Assert.DoesNotContain("corrupt", failure.Message);
        Assert.StartsWith("The worker exited with code 0xC0000005", worker.ExitReason);
        Assert.DoesNotContain("corrupt", worker.ExitReason);
    }

    [Theory]
    [InlineData(unchecked((int)0xC0000005), "0xC0000005: native code in it used memory it may not (access violation)")]
    [InlineData(unchecked((int)0xC0000374), "0xC0000374: native code in it damaged its own heap")]
    [InlineData(unchecked((int)0x80008096), "0x80008096: the .NET runtime it needs is not installed")]
    [InlineData(7, "exited with code 7")]
    public void AnExitCodeIsPutIntoWordsOnlyWhenItHasAMeaning(int exitCode, string expected) => Assert.EndsWith(expected, WorkerExit.Describe(exitCode));

    [Theory]
    [InlineData(ProcessReach.Refused, false, "App (12): it runs as administrator or as another user, and WpfStudio does not. Close WpfStudio, start it with 'Run as administrator'")]
    [InlineData(ProcessReach.Refused, true, "App (12), even as administrator")]
    [InlineData(ProcessReach.Gone, false, "App (12) is not running any more.")]
    public void ATargetOutOfReachSaysWhyAndWhatToDo(ProcessReach reach, bool elevated, string expected) =>
        Assert.Contains(expected, PrivilegeLevel.Explain(reach, elevated, "App (12)"));

    [Fact]
    public void ATargetWithinReachNeedsNoExplanation()
    {
        Assert.Null(PrivilegeLevel.Explain(ProcessReach.Open, false, "App (12)"));
        Assert.Null(PrivilegeLevel.WhyOutOfReach(Environment.ProcessId));
    }

    [Theory]
    [InlineData(true, false, "WpfStudio runs as administrator and its worker without administrator rights")]
    [InlineData(false, true, "WpfStudio runs without administrator rights and its worker as administrator")]
    [InlineData(false, null, "the worker's pipe belongs to another user or privilege level")]
    public void ARefusedPipeNamesBothSidesWhenTheyAreKnown(bool elevated, bool? worker, string expected) => Assert.Contains(expected, PrivilegeLevel.PipeRefused(elevated, worker));

    [Fact]
    public void OnlyWindowsAskingForAdministratorRightsExplainsAFailedStart()
    {
        Assert.StartsWith("App.exe asks for administrator rights", PrivilegeLevel.WhyNotStarted(new Win32Exception(740), @"C:\apps\App.exe"));
        Assert.Null(PrivilegeLevel.WhyNotStarted(new Win32Exception(2), @"C:\apps\App.exe"));
        Assert.Null(PrivilegeLevel.WhyNotStarted(new InvalidOperationException("no"), @"C:\apps\App.exe"));
    }

    [Fact]
    public void AProcessThatRefusesToBeOpenedIsTold()
    {
        var start = new ProcessStartInfo("ping") { ArgumentList = { "-n", "120", "127.0.0.1" }, CreateNoWindow = true, RedirectStandardOutput = true };
        using var process = Process.Start(start)!;
        try
        {
            Assert.Equal(ProcessReach.Open, PrivilegeLevel.Reach(process.Id));
            LockOut(process.SafeHandle);
            // An administrator's .NET programs hold the debug privilege, which opens it all the same.
            if (!PrivilegeLevel.IsElevated) Assert.Contains("start it with 'Run as administrator'", PrivilegeLevel.WhyOutOfReach(process.Id, "ping"));
        }
        finally { process.Kill(); }
        process.WaitForExit();
    }

    /// <summary>Lets nobody open the process from here on, as Windows lets no ordinary program open one that runs as administrator.</summary>
    private static void LockOut(SafeProcessHandle process)
    {
        var acl = new RawAcl(GenericAcl.AclRevision, 0);
        var bytes = new byte[acl.BinaryLength];
        acl.GetBinaryForm(bytes, 0);
        Assert.Equal(0, SetSecurityInfo(process, 6, 4, 0, 0, bytes, 0));
    }

    [DllImport("advapi32.dll")]
    private static extern int SetSecurityInfo(SafeProcessHandle handle, int objectType, int information, nint owner, nint group, byte[] acl, nint audit);
}
