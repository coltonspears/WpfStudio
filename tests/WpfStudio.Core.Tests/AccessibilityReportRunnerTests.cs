using WpfStudio.Contracts;
using WpfStudio.Core.Accessibility;

namespace WpfStudio.Core.Tests;

/// <summary>The accessibility report run: one project pass after another, retries when the worker refuses, and cancelling part way.</summary>
public sealed class AccessibilityReportRunnerTests
{
    private static readonly string Root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Shop"));
    private static readonly DateTimeOffset When = new(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);

    private static WorkspaceDiagnostic Diagnostic(string id, string severity, string file, int line) =>
        new(id, "Message " + id, severity, Path.Combine(Root, file), line, 1, 0, 1, null, "Shop(net8.0-windows)");

    private static XamlFileAnalysisResult File(string file, params WorkspaceDiagnostic[] diagnostics) =>
        new(Path.Combine(Root, file), Path.Combine(Root, "Shop.csproj"), "Shop", 1, "hash", "Analyzed", diagnostics);

    [Fact]
    public async Task EveryProjectIsCheckedAndOnlyAccessibilityFindingsAreListed()
    {
        var targets = new[] { new AccessibilityReportTarget("Shop", Path.Combine(Root, "Shop.csproj"), 2), new AccessibilityReportTarget("Shop.Core", Path.Combine(Root, "Core.csproj"), 0) };
        var asked = new List<string>();
        var progress = new List<AccessibilityReportProgress>();
        var result = await AccessibilityReportRunner.RunAsync(targets, (project, _) =>
        {
            asked.Add(project);
            return Task.FromResult(new XamlProjectAnalysisResult(1, 1, true,
                [File("Views/Main.xaml", Diagnostic("WSA001", "Info", "Views/Main.xaml", 4), Diagnostic("XAMLSCHEMA001", "Error", "Views/Main.xaml", 2)),
                 File("Views/About.xaml", Diagnostic("WSA009", "Warning", "Views/About.xaml", 9)),
                 new(Path.Combine(Root, "Views/Old.xaml"), Path.Combine(Root, "Shop.csproj"), "Shop", null, null, "Unavailable", [])], 3));
        }, Root, When, new SynchronousProgress(progress), CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal([Path.Combine(Root, "Shop.csproj")], asked);
        Assert.Equal((2, 1, 2, 1, false), (result.Findings, result.Warnings, result.FilesChecked, result.Projects, result.Cancelled));
        var text = result.Markdown.ReplaceLineEndings("\n");
        Assert.Contains("Checked 2 XAML files in 1 project", text);
        Assert.Contains("| Shop | 2 | 1 | 1 | 1 file not checked |", text);
        Assert.Contains("- Views/About.xaml(9): Message WSA009 (WSA009)", text);
        Assert.DoesNotContain("XAMLSCHEMA001", text);
        Assert.Equal([new AccessibilityReportProgress(0, 1, "Shop"), new AccessibilityReportProgress(1, 1, "")], progress);
    }

    [Fact]
    public async Task ARefusedProjectIsAskedAgainAndThenListedWithTheReason()
    {
        int calls = 0;
        var result = await AccessibilityReportRunner.RunAsync([new("Shop", "Shop.csproj", 4)], (_, _) =>
        {
            calls++;
            return Task.FromResult(new XamlProjectAnalysisResult(1, 1, false, [], 0, Status: "Current XAML fields are being synchronized."));
        }, Root, When, null, CancellationToken.None, TimeSpan.Zero);

        Assert.Equal(AccessibilityReportRunner.Attempts, calls);
        Assert.Contains("| Shop | 0 | 0 | 0 | 4 files not checked. Not checked: Current XAML fields are being synchronized. |", result!.Markdown);

        int second = 0;
        var recovered = await AccessibilityReportRunner.RunAsync([new("Shop", "Shop.csproj", 1)], (_, _) => Task.FromResult(++second == 1
            ? new XamlProjectAnalysisResult(1, 1, false, [], 0)
            : new XamlProjectAnalysisResult(1, 1, true, [File("A.xaml", Diagnostic("WSA004", "Info", "A.xaml", 1))], 1)), Root, When, null, CancellationToken.None, TimeSpan.Zero);
        Assert.Equal(1, recovered!.Findings);
    }

    [Fact]
    public async Task AWorkerFailureIsReportedForThatProjectAndTheOthersAreStillChecked()
    {
        var result = await AccessibilityReportRunner.RunAsync([new("A", "A.csproj", 1), new("B", "B.csproj", 1)], (project, _) => project == "A.csproj"
            ? throw new InvalidOperationException("The language worker is disconnected")
            : Task.FromResult(new XamlProjectAnalysisResult(1, 1, true, [File("B.xaml")], 1)), Root, When, null, CancellationToken.None);
        Assert.Contains("| A | 0 | 0 | 0 | 1 file not checked. Not checked: The language worker is disconnected. |", result!.Markdown);
        Assert.Contains("| B | 1 | 0 | 0 |  |", result.Markdown);
    }

    [Fact]
    public async Task CancellingKeepsWhatWasCheckedAndNothingWhenNothingWas()
    {
        using var cancel = new CancellationTokenSource();
        var result = await AccessibilityReportRunner.RunAsync([new("A", "A.csproj", 1), new("B", "B.csproj", 1)], async (project, token) =>
        {
            if (project == "B.csproj")
            {
                await cancel.CancelAsync();
                token.ThrowIfCancellationRequested();
            }
            return new XamlProjectAnalysisResult(1, 1, true, [File("A.xaml", Diagnostic("WSA002", "Info", "A.xaml", 3))], 1);
        }, Root, When, null, cancel.Token);
        Assert.True(result!.Cancelled);
        Assert.Equal(1, result.Projects);
        Assert.StartsWith("# XAML accessibility report", result.Markdown);
        Assert.Contains("Stopped before the end", result.Markdown);

        using var early = new CancellationTokenSource();
        await early.CancelAsync();
        Assert.Null(await AccessibilityReportRunner.RunAsync([new("A", "A.csproj", 1)], (_, _) => Task.FromResult(new XamlProjectAnalysisResult(1, 1, true, [], 0)),
            Root, When, null, early.Token));
    }

    /// <summary>Progress&lt;T&gt; reports on the thread pool; the test needs the reports in order and before the run returns.</summary>
    private sealed class SynchronousProgress(List<AccessibilityReportProgress> reports) : IProgress<AccessibilityReportProgress>
    {
        public void Report(AccessibilityReportProgress value) => reports.Add(value);
    }
}
