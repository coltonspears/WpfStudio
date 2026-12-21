using System.Diagnostics;

namespace WpfStudio.Workspace;

internal static class ProcessRunner
{
    public static ProcessStartInfo DotNet(string directory, params string[] arguments)
    {
        var start = Create("dotnet", directory, arguments);
        start.Environment["DOTNET_NOLOGO"] = "1";
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        return start;
    }

    public static ProcessStartInfo Create(string fileName, string directory, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(fileName) { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        ClearInheritedToolchain(start);
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return start;
    }

    internal static void ClearInheritedToolchain(ProcessStartInfo start)
    {
        // IDEs and test runners can inherit their own SDK's paths. Those must not override the opened project's global.json.
        foreach (var name in new[] { "MSBuildSDKsPath", "MSBUILD_EXE_PATH", "MSBuildExtensionsPath", "MSBuildExtensionsPath32", "MSBuildExtensionsPath64", "MSBuildToolsPath", "MSBuildBinPath", "DOTNET_MSBUILD_SDK_RESOLVER_SDKS_DIR", "DOTNET_MSBUILD_SDK_RESOLVER_SDKS_VER", "DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR" }) start.Environment.Remove(name);
    }

    public static async Task<(int ExitCode, string Output, string Error)> CaptureAsync(ProcessStartInfo start, CancellationToken cancellationToken)
    {
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {start.FileName}.");
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        using var registration = cancellationToken.Register(() => Kill(process));
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return (process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
        }
        catch
        {
            Kill(process);
            // A cancelled capture ends only once its process has. Until then the process holds its working directory, often
            // the project's folder, which the caller may be about to delete, or the person to move, once the work is cancelled.
            await WaitForKilledExitAsync(process).ConfigureAwait(false);
            WpfStudio.Contracts.TaskObservation.Forget(output);
            WpfStudio.Contracts.TaskObservation.Forget(error);
            throw;
        }
    }

    // A killed process needs no time of its own to end, so this is only a bound for one the system cannot end.
    private static readonly TimeSpan KilledExitWait = TimeSpan.FromSeconds(5);

    private static async Task WaitForKilledExitAsync(Process process)
    {
        try
        {
            await process.WaitForExitAsync(CancellationToken.None).WaitAsync(KilledExitWait).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }

    internal static void Kill(Process process) => WpfStudio.Hosting.ProcessLaunch.TryKill(process, entireProcessTree: true);
}
