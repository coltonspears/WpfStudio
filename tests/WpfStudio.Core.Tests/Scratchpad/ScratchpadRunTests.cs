using System.Diagnostics;
using WpfStudio.Core.Scratchpad;
using Xunit.Abstractions;

namespace WpfStudio.Core.Tests.Scratchpad;

/// <summary>
/// Real runs with the installed .NET SDK, in folders of their own under the temp folder (with spaces in their names). Each run
/// takes seconds, so there are few, and the tests of one class run one after the other.
/// </summary>
public sealed class ScratchpadRunTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-ScratchpadRun-" + Guid.NewGuid().ToString("N"), "scratch pads");
    private readonly ScratchpadRunner _runner = new();
    private static readonly TimeSpan Deadline = TimeSpan.FromMinutes(4);

    public void Dispose()
    {
        var top = Path.GetDirectoryName(_root)!;
        for (var attempt = 0; attempt < 5 && Directory.Exists(top); attempt++)
        {
            try
            {
                Directory.Delete(top, recursive: true);
            }
            catch (IOException)
            {
                Thread.Sleep(200 << attempt);
            }
            catch (UnauthorizedAccessException)
            {
                Thread.Sleep(200 << attempt);
            }
        }
    }

    private string Write(string name, string text, string? folder = null)
    {
        var directory = folder ?? _root;
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, text);
        return path;
    }

    private async Task<(ScratchpadRunResult Result, Listener Listener)> RunAsync(string file, CancellationToken cancellationToken = default)
    {
        var listener = new Listener();
        var result = await _runner.RunAsync(file, listener, cancellationToken).WaitAsync(Deadline, CancellationToken.None);
        output.WriteLine(string.Join(Environment.NewLine, listener.Lines.Select(line => (line.IsError ? "! " : "  ") + line.Text)));
        return (result, listener);
    }

    [Fact]
    public async Task TheInstalledSdkCanRunAFile()
    {
        var check = await _runner.CheckSdkAsync(Path.GetTempPath(), CancellationToken.None);
        Assert.True(check.CanRun, check.Message);
        Assert.Matches(@"^\d+\.\d+\.\d+", check.Version);
    }

    [Fact]
    public async Task HelloWorldRunsAndItsOutputArrives()
    {
        var file = Write("Hello world.cs", "Console.WriteLine(\"Hello, scratchpad\");\nConsole.Error.WriteLine(\"to stderr\");\nreturn 3;\n");
        var (result, listener) = await RunAsync(file);
        Assert.Equal(3, result.ExitCode);
        Assert.False(result.BuildFailed);
        Assert.False(result.Cancelled);
        Assert.Contains(listener.Lines, line => line.Text == "Hello, scratchpad" && !line.IsError);
        Assert.Contains(listener.Lines, line => line.Text == "to stderr" && line.IsError);
        Assert.Equal(ScratchpadPhase.Building, listener.Phases[0]);
        Assert.Equal(ScratchpadPhase.Running, listener.Phases[1]);
        Assert.Equal(ScratchpadPhase.Finished, listener.Phases[^1]);
    }

    [Fact]
    public async Task TheStartingProgramRunsAndDumpWritesJson()
    {
        // Code typed below the template's last line still compiles: the template ends with statements, not a type declaration (CS8803).
        var file = Write("Scratch 1.cs", ScratchpadTemplate.StartingProgram("Scratch 1") + "Console.WriteLine(\"Typed at the end\");" + Environment.NewLine);
        var (result, listener) = await RunAsync(file);
        Assert.Equal(0, result.ExitCode);
        Assert.Empty(result.Diagnostics);
        // A file with a #:property is built by MSBuild, whose last line names the file: that is where building ends.
        Assert.NotNull(result.BuildTime);
        Assert.NotNull(result.RunTime);
        Assert.Equal([ScratchpadPhase.Building, ScratchpadPhase.Running, ScratchpadPhase.Finished], listener.Phases);
        var text = string.Join("\n", listener.Lines.Select(line => line.Text));
        Assert.Contains("Hello from Scratch 1: the sum is 15", text, StringComparison.Ordinal);
        Assert.Contains("Squares:", text, StringComparison.Ordinal);
        Assert.Contains("\"Square\": 25", text, StringComparison.Ordinal);
        Assert.Contains("Typed at the end", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACompileErrorIsReportedWithItsLine()
    {
        var file = Write("Broken (1).cs", "var a = 1;\nConsole.WriteLine(a)\nint unused;\n");
        var (result, listener) = await RunAsync(file);
        Assert.True(result.BuildFailed);
        Assert.NotEqual(0, result.ExitCode);
        var error = Assert.Single(result.Diagnostics, diagnostic => diagnostic.IsError);
        Assert.Equal(("CS1002", 2), (error.Code, error.Line));
        Assert.True(ScratchpadOutput.SamePath(error.Path, file), error.Path);
        Assert.Equal("1 error; first at line 2", ScratchpadOutput.Summary(result.Diagnostics, file));
        Assert.DoesNotContain(ScratchpadPhase.Running, listener.Phases);
    }

    [Fact]
    public async Task AThrownExceptionsFramesPointIntoTheFile()
    {
        var file = Write("Throws.cs", "Console.WriteLine(\"before\");\nFail(2);\n\nstatic void Fail(int depth) =>\n    throw new InvalidOperationException(\"boom \" + depth);\n");
        var (result, listener) = await RunAsync(file);
        Assert.NotEqual(0, result.ExitCode);
        Assert.False(result.BuildFailed);
        Assert.Contains(listener.Lines, line => line.Text.Contains("InvalidOperationException: boom 2", StringComparison.Ordinal));
        Assert.Equal([5, 2], result.Frames.Select(frame => frame.Line));
    }

    [Fact]
    public async Task InputIsClosedSoReadLineReturnsNull()
    {
        var file = Write("Input.cs", "Console.WriteLine(Console.ReadLine() is null ? \"input closed\" : \"input open\");\n");
        var (result, listener) = await RunAsync(file);
        Assert.Equal(0, result.ExitCode);
        Assert.Contains(listener.Lines, line => line.Text == "input closed");
    }

    [Fact]
    public async Task StopEndsAnEndlessProgramAndItsProcessTree()
    {
        var file = Write("Forever.cs", "Console.WriteLine(\"pid \" + Environment.ProcessId);\nwhile (true) Thread.Sleep(20);\n");
        var listener = new Listener();
        using var stop = new CancellationTokenSource();
        var run = _runner.RunAsync(file, listener, stop.Token);
        var pid = await listener.WaitForAsync(text => text.StartsWith("pid ", StringComparison.Ordinal), Deadline);
        stop.Cancel();
        var result = await run.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.True(result.Cancelled);
        Assert.Null(result.ExitCode);
        // The program itself is a child of `dotnet run`; it must be gone as well.
        var program = int.Parse(pid[4..], System.Globalization.CultureInfo.InvariantCulture);
        var gone = Stopwatch.StartNew();
        while (IsRunning(program) && gone.Elapsed < TimeSpan.FromSeconds(30)) await Task.Delay(100);
        Assert.False(IsRunning(program), "The scratchpad's program still runs after Stop.");
    }

    private static bool IsRunning(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    [Fact]
    public async Task AProjectReferenceLetsTheScratchpadCallTheProjectsCode()
    {
        var library = Path.Combine(Path.GetDirectoryName(_root)!, "My Lib");
        var project = Write("My Lib.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable></PropertyGroup>\n</Project>\n", library);
        Write("Greeter.cs", "namespace MyLib;\npublic static class Greeter { public static string Hello(string name) => \"Hello, \" + name + \" from the library\"; }\n", library);
        var file = Path.Combine(_root, "Uses library.cs");
        var change = ScratchpadProjects.Toggle("Console.WriteLine(MyLib.Greeter.Hello(\"scratchpad\"));\n", file, project, "My Lib", ["net10.0"]);
        Write("Uses library.cs", change.Text);

        var (result, listener) = await RunAsync(file);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains(listener.Lines, line => line.Text == "Hello, scratchpad from the library");
    }

    [Fact]
    public async Task AWpfProjectReferenceBuildsForWindows()
    {
        var library = Path.Combine(Path.GetDirectoryName(_root)!, "Wpf Lib");
        // Off Windows the SDK builds Windows projects only when asked to; on Windows the property changes nothing.
        var project = Write("Wpf Lib.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup><TargetFramework>net10.0-windows</TargetFramework><UseWPF>true</UseWPF><EnableWindowsTargeting>true</EnableWindowsTargeting></PropertyGroup>\n</Project>\n", library);
        Write("Calc.cs", "namespace WpfLib;\npublic static class Calc { public static int Twice(int n) => n * 2; public static string Brush => nameof(System.Windows.Media.Brushes); }\n", library);
        var file = Path.Combine(_root, "Uses wpf.cs");
        var text = ScratchpadProjects.Toggle("Console.WriteLine(WpfLib.Calc.Twice(21) + \" \" + WpfLib.Calc.Brush);\n", file, project, "Wpf Lib", ["net10.0-windows"]).Text;
        Assert.Equal("net10.0-windows", ScratchpadDirectives.Property(text, "TargetFramework"));
        if (!OperatingSystem.IsWindows()) text = ScratchpadDirectives.SetProperty(text, "EnableWindowsTargeting", "true");
        Write("Uses wpf.cs", text);

        var (result, listener) = await RunAsync(file);

        Assert.False(result.BuildFailed, string.Join(Environment.NewLine, result.Diagnostics));
        Assert.NotNull(result.BuildTime);
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(0, result.ExitCode);
            Assert.Contains(listener.Lines, line => line.Text == "42 Brushes");
        }
        else
        {
            // The build is all that can be checked here: the Windows Desktop runtime does not exist off Windows.
            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains(listener.Lines, line => line.Text.Contains("Microsoft.WindowsDesktop.App", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task APackageDirectiveRestoresAndRunsWhenNuGetIsReachable()
    {
        if (await NuGetUnreachableAsync() is { } reason)
        {
            output.WriteLine("Skipped at run time: nuget.org cannot be reached from here (" + reason + ").");
            return;
        }
        var file = Write("Package.cs", ScratchpadDirectives.SetPackage("using Humanizer;\nConsole.WriteLine(\"some_title_here\".Humanize());\n", "Humanizer.Core", "2.14.1"));
        var (result, listener) = await RunAsync(file);
        Assert.Equal(0, result.ExitCode);
        Assert.Contains(listener.Lines, line => line.Text == "some title here");
    }

    private static async Task<string?> NuGetUnreachableAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            using var response = await http.GetAsync("https://api.nuget.org/v3-flatcontainer/humanizer.core/index.json");
            return response.IsSuccessStatusCode ? null : "HTTP " + (int)response.StatusCode;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            return exception.Message;
        }
    }

    internal sealed class Listener : IScratchpadRunListener
    {
        private readonly Lock _gate = new();
        private readonly List<(string Text, bool IsError)> _lines = [];
        private readonly List<ScratchpadPhase> _phases = [];

        public IReadOnlyList<(string Text, bool IsError)> Lines
        {
            get
            {
                lock (_gate) return _lines.ToArray();
            }
        }

        public IReadOnlyList<ScratchpadPhase> Phases
        {
            get
            {
                lock (_gate) return _phases.ToArray();
            }
        }

        public void PhaseChanged(ScratchpadPhase phase, TimeSpan? buildTime)
        {
            lock (_gate) _phases.Add(phase);
        }

        public void Line(string text, bool isError)
        {
            lock (_gate) _lines.Add((text, isError));
        }

        public async Task<string> WaitForAsync(Func<string, bool> match, TimeSpan deadline)
        {
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < deadline)
            {
                if (Lines.FirstOrDefault(line => match(line.Text)).Text is { } found) return found;
                await Task.Delay(50);
            }
            throw new TimeoutException("The expected output did not arrive. Output so far:" + Environment.NewLine + string.Join(Environment.NewLine, Lines.Select(line => line.Text)));
        }
    }
}
