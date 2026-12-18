using WpfStudio.Contracts;

namespace WpfStudio.Shell.Tests;

/// <summary>The Problems pane's context menu: a rule's severity in .editorconfig, and what is offered for which problem.</summary>
public sealed class ProblemRuleActionsTests
{
    /// <summary>
    /// A problem in a file of an open solution. No editor, build or analysis reports it, so the pane drops it as its selection the next time
    /// it rebuilds its rows, and opening the solution has queued such a rebuild. A test therefore selects it with <see cref="Select"/> and
    /// uses the selection before it awaits anything, as a click on the context menu does. Each test runs on its own dispatcher thread, where
    /// that rebuild waits its turn: posted inline, it ran on the thread that queued it and could drop the selection between the two.
    /// </summary>
    private static async Task<WorkspaceDiagnostic> CreateProblemAsync(ShellTestContext test, string id = "CA1822", string file = "Src/Orders.cs")
    {
        test.Shell.Workspace = new WorkspaceSnapshot(Path.Combine(test.Root, "App.sln"), "test", [], []);
        var path = Path.GetFullPath(await test.CreateFileAsync(file, "class Orders { }\n"));
        return new WorkspaceDiagnostic(id, "Member 'Total' does not access instance data", "Info", path, 1, 7, 6, 6, HelpLink: "https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1822");
    }
    private static void Select(ShellTestContext test, WorkspaceDiagnostic problem)
    {
        test.Shell.Problems.Selected = problem;
        Assert.Equal(problem, test.Shell.Problems.Selected);
    }

    [Fact]
    public Task ASeverityWithoutAnEditorConfigCreatesOneAtTheSolutionRootAndSavesIt() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        Select(test, await CreateProblemAsync(test));
        Assert.True(test.Shell.Problems.CanConfigureSelected);

        var pending = test.Shell.SetRuleSeverityCommand.ExecuteAsync("none");
        await UntilAsync(test, () => test.Shell.IsPreviewOpen);
        var change = Assert.Single(test.Shell.ChangeReview.Changes);
        var newLine = Environment.NewLine;
        Assert.Equal($"root = true{newLine}{newLine}[*.cs]{newLine}dotnet_diagnostic.CA1822.severity = none{newLine}", change.After);
        test.Shell.ChangeReview.AcceptCommand.Execute(null);
        await pending;

        Assert.Equal(change.After, await File.ReadAllTextAsync(Path.Combine(test.Root, ".editorconfig")));
        Assert.Contains("Set CA1822 to none", test.Shell.Status);
        Assert.Empty(test.Dialogs.Errors);
    });

    [Fact]
    public Task ASeverityInTheNearestEditorConfigIsUpdatedInPlace() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var config = await test.CreateFileAsync("Src/.editorconfig", "[*.cs]\r\ndotnet_diagnostic.CA1822.severity = warning\r\nindent_size = 4\r\n");
        Select(test, await CreateProblemAsync(test));

        var pending = test.Shell.SetRuleSeverityCommand.ExecuteAsync("error");
        await UntilAsync(test, () => test.Shell.IsPreviewOpen);
        test.Shell.ChangeReview.AcceptCommand.Execute(null);
        await pending;

        Assert.Equal("[*.cs]\r\ndotnet_diagnostic.CA1822.severity = error\r\nindent_size = 4\r\n", await File.ReadAllTextAsync(config));
        Assert.False(File.Exists(Path.Combine(test.Root, ".editorconfig")));
    });

    [Fact]
    public Task ADeclinedReviewChangesNothing() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        Select(test, await CreateProblemAsync(test));
        var pending = test.Shell.SetRuleSeverityCommand.ExecuteAsync("warning");
        await UntilAsync(test, () => test.Shell.IsPreviewOpen);
        test.Shell.ChangeReview.CancelCommand.Execute(null);
        await pending;
        Assert.False(File.Exists(Path.Combine(test.Root, ".editorconfig")));
        Assert.Equal("The rule's severity was not changed.", test.Shell.Status);
    });

    [Fact]
    public Task AXamlProblemOffersNeitherSuppressionNorSeverity() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var problem = await CreateProblemAsync(test, "XAMLBIND001", "Views/MainWindow.xaml");
        Select(test, problem);
        Assert.False(test.Shell.Problems.CanConfigureSelected);

        await test.Shell.SuppressInSourceCommand.ExecuteAsync(null);
        Assert.Contains("Problems in XAML cannot be suppressed", test.Shell.Status);
        Select(test, problem);
        await test.Shell.SetRuleSeverityCommand.ExecuteAsync("none");
        Assert.Equal("Select a problem in a C# file to set its rule's severity.", test.Shell.Status);
        Assert.False(test.Shell.IsPreviewOpen);
        Assert.False(File.Exists(Path.Combine(test.Root, ".editorconfig")));
    });

    [Fact]
    public Task TheMessageIsCopiedAndTheDocumentationOpenedThroughTheDesktop() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var problem = await CreateProblemAsync(test);
        Select(test, problem);
        Assert.True(test.Shell.Problems.HasSelectedHelpLink);

        test.Shell.CopyProblemMessageCommand.Execute(null);
        Assert.Equal(problem.Message, Assert.Single(test.Desktop.Copied));
        test.Shell.OpenProblemDocumentationCommand.Execute(null);
        Assert.Equal(problem.HelpLink, Assert.Single(test.Desktop.Opened));

        test.Shell.Problems.Selected = problem with { HelpLink = "file:///C:/Windows/notepad.exe" };
        Assert.False(test.Shell.Problems.HasSelectedHelpLink);
        test.Shell.OpenProblemDocumentationCommand.Execute(null);
        Assert.Single(test.Desktop.Opened);
    });

    private static async Task UntilAsync(ShellTestContext test, Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(20);
        Assert.True(condition(), $"Status: {test.Shell.Status}; errors: {string.Join(" | ", test.Dialogs.Errors)}");
    }
}
