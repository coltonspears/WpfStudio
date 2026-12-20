using System.Diagnostics;
using System.Reflection;

namespace WpfStudio.Profiling.Tests.Tracing;

/// <summary>
/// The trace workload fixture as a running process. It prints READY, then does a round of known work for each
/// <c>run</c> or <c>cpu</c> line it reads and answers DONE.
/// </summary>
internal sealed class TraceWorkloadProcess(Process process) : IDisposable
{
    public Process Process { get; } = process;

    public static string Root
    {
        get
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root is not null && !File.Exists(Path.Combine(root.FullName, "WpfStudio.sln"))) root = root.Parent;
            return root?.FullName ?? throw new InvalidOperationException("The tests do not run from inside the repository.");
        }
    }

    public static string Configuration => typeof(TraceWorkloadProcess).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;

    public static string Assembly => Path.Combine(Root, "tests", "WpfStudio.Profiling.Tests", "Fixtures", "TraceWorkload", "bin", Configuration, "net10.0", "WpfStudio.TraceWorkload.dll");

    /// <summary>The same program built for .NET Framework, which Windows runs by itself.</summary>
    public static string FrameworkProgram => Path.Combine(Root, "tests", "WpfStudio.Profiling.Tests", "Fixtures", "TraceWorkload", "bin", Configuration, "net48", "WpfStudio.TraceWorkload.exe");

    public static async Task<TraceWorkloadProcess> StartAsync(Dictionary<string, string>? environment = null, bool framework = false)
    {
        var start = new ProcessStartInfo(framework ? FrameworkProgram : "dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        if (!framework) start.ArgumentList.Add(Assembly);
        foreach (var (key, value) in environment ?? []) start.Environment[key] = value;
        var process = Process.Start(start)!;
        try
        {
            Assert.StartsWith("READY", await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30)), StringComparison.Ordinal);
            return new(process);
        }
        catch
        {
            if (!process.HasExited) process.Kill();
            process.Dispose();
            throw;
        }
    }

    public async Task CommandAsync(string command)
    {
        await Process.StandardInput.WriteLineAsync(command);
        await Process.StandardInput.FlushAsync();
        Assert.Equal("DONE", await Process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60)));
    }

    public void Dispose()
    {
        try
        {
            if (!Process.HasExited) Process.Kill();
        }
        catch (InvalidOperationException) { }
        Process.Dispose();
    }
}
