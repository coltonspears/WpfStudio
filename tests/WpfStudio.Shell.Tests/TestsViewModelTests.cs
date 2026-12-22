using Microsoft.Extensions.DependencyInjection;
using WpfStudio.App.Features.Testing;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Workspace;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.Shell.Tests;

/// <summary>Runs after the other tests and not beside them: each of these builds and runs a project, and some of the others measure time.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TestRunCollection
{
    public const string Name = "Test runs";
}

/// <summary>The Tests pane in the shell against a real xUnit project.</summary>
[Collection(TestRunCollection.Name)]
public sealed class TestsViewModelTests
{
    private const string Project = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
          <ItemGroup>
            <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
            <PackageReference Include="xunit" Version="2.9.3" />
            <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
          </ItemGroup>
        </Project>
        """;

    private const string Cart = """
        using Xunit;
        namespace Shop;
        public class CartTests
        {
            [Fact] public void Adds() { }
            [Fact]
            public void Fails()
            {
                Assert.Equal(1, 2);
            }
            [Theory, InlineData(1), InlineData(2)] public void Many(int n) => Assert.Equal(1, n);
        }
        """;

    private const string Other = "using Xunit;\nnamespace Shop;\npublic class OtherTests { [Fact(Skip = \"not now\")] public void Waits() { } }\n";

    [Fact]
    public Task AllTestsAreListedRunAndRunAgainUntilTheyPass() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var tests = shell.Tests;
        var (project, cart) = await OpenAsync(test);

        // Nothing is looked for before the pane is seen.
        Assert.Empty(tests.Projects);
        tests.IsShown = true;
        await WaitForAsync(() => tests.Projects.Count > 0);
        var root = Assert.Single(tests.Projects);
        Assert.Equal(("Shop.Tests", TestOutcome.NotRun, "4 not run"), (root.Name, root.Outcome, tests.Status));
        Assert.Equal(["CartTests", "OtherTests"], root.Children.Select(type => type.Name));
        Assert.Equal(["Adds", "Fails", "Many"], root.Children[0].Children.Select(row => row.Name));
        Assert.False(tests.RunFailedCommand.CanExecute(null));
        Assert.False(tests.RunAgainCommand.CanExecute(null));

        await shell.TestCommand.ExecuteAsync(null);
        Assert.Equal("2 of 5 tests failed", shell.Status);
        Assert.Equal("2 failed · 2 passed · 1 skipped", tests.Status);
        Assert.Equal((TestOutcome.Passed, TestOutcome.Failed, TestOutcome.Failed), (Row("Adds").Outcome, Row("Fails").Outcome, Row("Many").Outcome));
        Assert.Equal([("(n: 1)", TestOutcome.Passed), ("(n: 2)", TestOutcome.Failed)], Row("Many").Children.Select(row => (row.Name, row.Outcome)));
        Assert.Equal(TestOutcome.Skipped, Row("Waits").Outcome);

        // The failure says what happened, and its line opens.
        tests.SelectedRow = Row("Fails");
        Assert.Contains("Assert.Equal() Failure", tests.Details!.Message, StringComparison.Ordinal);
        var frame = Assert.Single(tests.Details.Frames, frame => frame.HasPlace);
        Assert.Equal("CartTests.cs:9", frame.Place);
        await tests.OpenFrameCommand.ExecuteAsync(frame);
        Assert.Equal((cart, 9), (shell.ActiveDocument!.State.Path, Cart[..shell.ActiveDocument.State.CaretOffset].Count(c => c == '\n') + 1));

        // The filter keeps what matches, and with it the rows above.
        tests.FailedOnly = true;
        Assert.Equal(["Fails", "Many"], Assert.Single(Assert.Single(tests.Projects).Children).Children.Select(row => row.Name));
        Assert.Equal("(n: 2)", Assert.Single(Row("Many").Children).Name);
        tests.Filter = "shop fails";
        Assert.Equal("Fails", Assert.Single(tests.Projects[0].Children[0].Children).Name);
        tests.ClearFilterCommand.Execute(null);
        Assert.Equal(2, tests.Projects[0].Children.Count);

        // An unsaved fix is saved, built and run, and the test that passed is not run with the others.
        var passed = Row("Adds").Result;
        shell.ActiveDocument.State.Content = Cart.Replace("Assert.Equal(1, 2)", "Assert.Equal(2, 2)", StringComparison.Ordinal).Replace("Assert.Equal(1, n)", "Assert.True(n > 0)", StringComparison.Ordinal);
        await tests.RunFailedCommand.ExecuteAsync(null);
        Assert.Equal("3 tests passed", shell.Status);
        Assert.Equal(TestOutcome.Passed, Row("Fails").Outcome);
        Assert.Same(passed, Row("Adds").Result);
        Assert.Equal(TestOutcome.Skipped, Row("Waits").Outcome);

        await tests.RunAgainCommand.ExecuteAsync(null);
        Assert.Equal("3 tests passed", shell.Status);

        TestNode Row(string name) => tests.Projects.SelectMany(row => row.Methods()).Single(row => row.Name == name);
    });

    [Fact]
    public Task TheTestAroundTheCaretRunsAndItsLensSaysHowItWent() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var tests = shell.Tests;
        var (_, cart) = await OpenAsync(test);
        await shell.OpenDocumentAsync(cart);
        var editor = shell.ActiveDocument!;
        editor.State.CaretLine = 9;
        await WaitForAsync(() => editor.CodeLenses.Any(entry => entry.Test is not null));
        var lens = editor.CodeLenses.Single(entry => entry.Name == "Fails");
        Assert.Equal(TestOutcome.NotRun, editor.TestOutcomes!(lens));
        int told = 0;
        editor.CodeLensChanged += () => told++;

        await shell.RunTestAtCaretCommand.ExecuteAsync(null);
        Assert.Equal("The test failed", shell.Status);
        Assert.Equal(TestOutcome.Failed, editor.TestOutcomes(lens));
        Assert.Equal(TestOutcome.NotRun, editor.TestOutcomes(editor.CodeLenses.Single(entry => entry.Name == "Adds")));
        Assert.Equal(TestOutcome.Failed, editor.TestOutcomes(editor.CodeLenses.Single(entry => entry.Name == "CartTests")));
        Assert.True(told > 0);

        // Outside any test the caret stands for the whole file.
        editor.State.CaretLine = 1;
        await shell.RunTestAtCaretCommand.ExecuteAsync(null);
        Assert.Equal("2 of 4 tests failed", shell.Status);
        Assert.Equal("2 failed · 2 passed · 1 not run", tests.Status);

        // A test that was typed a moment ago is found, whether or not the language service has heard of it yet.
        editor.State.Content = Cart.Replace("[Fact] public void Adds() { }", "[Fact] public void Adds() { } [Fact] public void IsNew() { }", StringComparison.Ordinal);
        await tests.RunDeclaredAsync("Shop.CartTests", "IsNew", debug: false);
        Assert.Equal("The test passed", shell.Status);
        Assert.Equal("2 failed · 3 passed · 1 not run", tests.Status);

        // A build that fails leaves the results as they were, and a test that is no longer there is not listed.
        editor.State.Content = Cart.Replace("Assert.Equal(1, 2)", "Assert.Wrong(1, 2)", StringComparison.Ordinal);
        var requested = new List<string>();
        shell.ToolRequested += requested.Add;
        await tests.RunAllCommand.ExecuteAsync(null);
        Assert.Equal("No test was run: the build failed", shell.Status);
        Assert.Equal("2 failed · 2 passed · 1 not run", tests.Status);
        Assert.Equal(Workbenches.Output, requested[^1]);
        Assert.Contains(shell.Diagnostics, diagnostic => diagnostic.Id == "CS0117" && diagnostic.Path == cart);
        Assert.False(shell.IsBusy);
    });

    [Fact]
    public Task StoppingARunKeepsWhatTheTestsDidBefore() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var tests = shell.Tests;
        var started = Path.Combine(test.Root, "started");
        var (_, cart) = await OpenAsync(test);
        await shell.TestCommand.ExecuteAsync(null);
        Assert.Equal("2 failed · 2 passed · 1 skipped", tests.Status);

        await shell.OpenDocumentAsync(cart);
        shell.ActiveDocument!.State.Content = Cart.Replace("Adds() { }", $"Adds() {{ System.IO.File.WriteAllText(@\"{started}\", \"\"); System.Threading.Thread.Sleep(60_000); }}", StringComparison.Ordinal);
        var adds = tests.Projects[0].Methods().Single(row => row.Name == "Adds");
        var run = tests.RunCommand.ExecuteAsync(adds);
        await WaitForAsync(() => File.Exists(started));
        Assert.Equal((true, true, TestOutcome.Running), (tests.IsRunning, shell.IsBusy, adds.Outcome));
        Assert.False(tests.RunAllCommand.CanExecute(null));
        shell.CancelOperationCommand.Execute(null);
        await run.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal((false, false, TestOutcome.Passed), (tests.IsRunning, shell.IsBusy, adds.Outcome));
        Assert.Equal("2 failed · 2 passed · 1 skipped", tests.Status);
        Assert.Equal("Test run cancelled", shell.Status);
    });

    [Fact]
    public Task ATestThatEndsTheWholeProcessIsNotASuccess() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var (_, cart) = await OpenAsync(test);
        await shell.OpenDocumentAsync(cart);
        // What passed by then is reported after a moment, and only that is known at the end.
        shell.ActiveDocument!.State.Content = """
            using Xunit;
            namespace Shop;
            public class CartTests { [Fact] public void Adds() { } }
            public class LastTests { [Fact] public void Ends() { System.Threading.Thread.Sleep(5_000); System.Environment.Exit(3); } }
            """;
        await shell.TestCommand.ExecuteAsync(null);
        Assert.Equal("Shop.Tests ended with an error, so results can be missing. Output says why.", shell.Status);
        Assert.Equal("1 passed · 1 skipped · 1 not run", shell.Tests.Status);
    });

    [Fact]
    public Task ATestHostTheDebuggerCannotAttachToIsNotLeftWaiting()
    {
        // Not a program, so starting it fails once the test host waits.
        var adapter = Path.Combine(Path.GetTempPath(), "WpfStudio-adapter-" + Guid.NewGuid().ToString("N") + ".exe");
        File.WriteAllText(adapter, "");
        return ShellTestContext.OnUiThreadAsync(async test =>
        {
            try
            {
                var shell = test.Shell;
                await OpenAsync(test);
                await shell.Tests.RunDeclaredAsync("Shop.CartTests", "Adds", debug: true).WaitAsync(TimeSpan.FromSeconds(60));
                Assert.Contains("The test was not debugged.", shell.Output, StringComparison.Ordinal);
                Assert.Equal((false, false, false), (shell.IsBusy, shell.Debugger.IsActive, shell.Tests.IsRunning));
                Assert.Equal("4 not run", shell.Tests.Status);
                var host = TestOutputLine.ParseWaitingHost(shell.Output.Split('\n').First(line => line.Contains("Process Id:", StringComparison.Ordinal)).TrimEnd());
                Assert.Throws<ArgumentException>(() => System.Diagnostics.Process.GetProcessById(host!.ProcessId));
            }
            finally
            {
                File.Delete(adapter);
            }
        }, services => services.AddSingleton<IDebugAdapterProvider>(new FixedAdapter(adapter)));
    }

    private sealed class FixedAdapter(string path) : IDebugAdapterProvider
    {
        public string Description => "the test adapter";
        public string? Locate() => path;
        public Task<string> InstallAsync(IProgress<string>? progress = null, CancellationToken cancellationToken = default) => Task.FromResult(path);
    }

    /// <summary>The debugger is downloaded by tools/Get-Debugger.ps1 and copied next to the tests by the build.</summary>
    private sealed class DebuggerFactAttribute : FactAttribute
    {
        public DebuggerFactAttribute()
        {
            if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "debugger", "netcoredbg.exe"))) Skip = "netcoredbg is not installed.";
        }
    }

    [DebuggerFact]
    public Task ABreakpointInATestIsHit() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var tests = shell.Tests;
        var (_, cart) = await OpenAsync(test);
        await shell.OpenDocumentAsync(cart);
        shell.ActiveDocument!.State.CaretLine = 9;
        await shell.Breakpoints.ToggleCommand.ExecuteAsync(null);
        var run = shell.DebugTestAtCaretCommand.ExecuteAsync(null);
        // The frames are read once it has stopped.
        await WaitForAsync(() => shell.Debugger.Frames.Count > 0 || run.IsCompleted);
        Assert.True(shell.Debugger.IsStopped, shell.Status + "\n" + shell.Output);
        Assert.Contains("Fails", shell.Debugger.Frames[0].Name, StringComparison.Ordinal);

        // The assertion fails next. Only the test framework catches that, so the debugger stops there too and says why.
        await shell.Debugger.ContinueCommand.ExecuteAsync(null);
        await WaitForAsync(() => shell.Debugger.ExceptionDetails.Length > 0 || run.IsCompleted);
        Assert.Contains("Assert.Equal() Failure", shell.Debugger.ExceptionDetails, StringComparison.Ordinal);
        Assert.True(shell.Debugger.IsStopped);
        await shell.Debugger.ContinueCommand.ExecuteAsync(null);
        await run.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal("The test failed", shell.Status);
        Assert.Equal(TestOutcome.Failed, tests.Outcome);
        await WaitForAsync(() => !shell.Debugger.IsActive);
    });

    [Fact]
    public Task AnotherSolutionStartsWithItsOwnTests() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var tests = shell.Tests;
        await OpenAsync(test);
        tests.IsShown = true;
        await WaitForAsync(() => tests.Projects.Count > 0);
        tests.SelectedRow = tests.Projects[0];

        string plain = await test.CreateFileAsync(@"Plain\Plain.csproj", "<Project Sdk='Microsoft.NET.Sdk'><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        Assert.Equal(0, (await new BuildService().RunAsync(new(plain, BuildOperation.Restore))).ExitCode);
        await shell.LoadWorkspaceAsync(plain);
        await WaitForAsync(() => tests.Status.StartsWith("No tests yet", StringComparison.Ordinal));
        Assert.Empty(tests.Projects);
        Assert.Null(tests.Selected);
        await shell.TestCommand.ExecuteAsync(null);
        Assert.False(shell.IsBusy);
    });

    private static async Task<(string Project, string Cart)> OpenAsync(ShellTestContext test)
    {
        string project = await test.CreateFileAsync(@"Shop\Shop.Tests.csproj", Project);
        string cart = await test.CreateFileAsync(@"Shop\CartTests.cs", Cart);
        await test.CreateFileAsync(@"Shop\OtherTests.cs", Other);
        Assert.Equal(0, (await new BuildService().RunAsync(new(project, BuildOperation.Restore))).ExitCode);
        await test.Shell.LoadWorkspaceAsync(project);
        return (project, cart);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        while (!condition()) await Task.Delay(20, timeout.Token);
    }
}
