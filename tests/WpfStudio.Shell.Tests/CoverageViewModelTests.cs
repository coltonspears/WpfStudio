using WpfStudio.Contracts;
using WpfStudio.Workspace;
using WpfStudio.Workspace.Coverage;

namespace WpfStudio.Shell.Tests;

/// <summary>Coverage in the shell against a real xUnit project, which the Microsoft collector of its test SDK measures.</summary>
[Collection(TestRunCollection.Name)]
public sealed class CoverageViewModelTests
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

    // Line 7 takes one of its two branches, line 8 never runs.
    private const string Price = """
        using Xunit;
        namespace Shop;
        public static class Price
        {
            public static int Of(int n)
            {
                if (n > 10)
                    return n * 2;
                return n;
            }
        }
        public class PriceTests { [Fact] public void Small() => Assert.Equal(3, Price.Of(3)); }
        """;

    [Fact]
    public Task ARunWithCoverageShowsWhichLinesRanInTheSummaryAndTheEditor() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var coverage = shell.Coverage;
        string project = await test.CreateFileAsync(@"Shop\Shop.Tests.csproj", Project);
        string price = await test.CreateFileAsync(@"Shop\PriceTests.cs", Price);
        Assert.Equal(0, (await new BuildService().RunAsync(new(project, BuildOperation.Restore))).ExitCode);
        await shell.LoadWorkspaceAsync(project);
        Assert.False(coverage.HasResult);

        // A run with coverage is a run like any other.
        await coverage.RunAllCommand.ExecuteAsync(null);
        Assert.Equal("The test passed", shell.Status);
        Assert.Equal("1 passed", shell.Tests.Status);
        var result = coverage.Result;
        Assert.NotNull(result);
        Assert.Equal("Microsoft code coverage", result.Collector);
        var file = result.For(price);
        Assert.NotNull(file);
        Assert.Equal((LineCoverage.Partial, LineCoverage.NotCovered, LineCoverage.Covered), (file.StateOf(7), file.StateOf(8), file.StateOf(9)));
        Assert.True(coverage.IsOpen);
        Assert.Contains("of lines covered", coverage.Summary, StringComparison.Ordinal);
        Assert.Equal("Ran just now with Microsoft code coverage", coverage.RunInfo);
        Assert.Contains(coverage.Rows, row => row.Name == "Shop.Tests");

        // The editor shows it, and goes to what did not run.
        await shell.OpenDocumentAsync(price);
        var editor = shell.ActiveDocument!;
        Assert.Same(file, editor.Coverage);
        editor.State.CaretLine = 1;
        await shell.NextUncoveredCommand.ExecuteAsync(null);
        Assert.Equal(7, Price[..editor.State.CaretOffset].Count(c => c == '\n') + 1);
        coverage.ShowInEditor = false;
        Assert.Null(editor.Coverage);
        coverage.ShowInEditor = true;
        Assert.Same(file, editor.Coverage);

        // It is kept for next time, outside the repository.
        await WaitForAsync(() => File.Exists(Path.Combine(new CoverageStore(Path.Combine(test.Root, "state")).FolderFor(project), "coverage.json")));

        // A plain run leaves coverage alone; Clear removes it everywhere.
        await shell.TestCommand.ExecuteAsync(null);
        Assert.Same(result, coverage.Result);
        coverage.ClearCommand.Execute(null);
        Assert.Null(coverage.Result);
        Assert.Null(editor.Coverage);
        Assert.False(File.Exists(Path.Combine(new CoverageStore(Path.Combine(test.Root, "state")).FolderFor(project), "coverage.json")));
    });

    private static async Task WaitForAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        while (!condition()) await Task.Delay(20, timeout.Token);
    }
}
