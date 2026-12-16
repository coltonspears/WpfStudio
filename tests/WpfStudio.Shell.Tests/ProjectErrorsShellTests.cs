using WpfStudio.Contracts;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

public sealed class ProjectErrorsShellTests
{
    private const string Store = "namespace Shop;\npublic class Store\n{\n    public void Save() { }\n}\n";
    private const string Caller = "namespace Shop;\npublic static class Caller { public static void Run(Store store) => store.Save(); }\n";

    [Fact]
    public Task AnErrorInAFileThatIsNotOpenIsListedOnceWhetherItIsThenBuiltOpenedOrFixed() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        string project = await test.CreateFileAsync("Library.csproj", "<Project Sdk='Microsoft.NET.Sdk'><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        string store = await test.CreateFileAsync("Store.cs", Store);
        string caller = await test.CreateFileAsync("Caller.cs", Caller);
        Assert.Equal(0, (await new BuildService().RunAsync(new(project, BuildOperation.Restore))).ExitCode);
        await shell.LoadWorkspaceAsync(project);
        await shell.OpenDocumentAsync(store);
        var editor = shell.ActiveDocument!;
        await WaitForAsync(() => editor.HasAnalyzed);
        Assert.Empty(Errors());

        editor.State.Content = Store.Replace("Save", "Keep", StringComparison.Ordinal);
        await WaitForAsync(() => Errors().Length > 0);
        var error = Assert.Single(Errors());
        Assert.Equal(("CS1061", caller, 2, "Library"), (error.Id, error.Path, error.Line, error.ProjectName));
        Assert.Equal(1, shell.Problems.ErrorCount);

        // The compiler says the same in a build, at the same place.
        await shell.BuildCommand.ExecuteAsync(null);
        Assert.Contains(shell.BuildAndLaunch.BuildDiagnostics, diagnostic => diagnostic.Id == "CS1061" && diagnostic.Severity == "Error");
        Assert.Equal(error, Assert.Single(Errors()));

        // Following the row opens the file. From the first moment to its own analysis and after, the error is listed exactly once.
        var counts = new List<int>();
        shell.Diagnostics.CollectionChanged += (_, _) => counts.Add(Errors().Length);
        await shell.NavigateDiagnosticCommand.ExecuteAsync(error);
        var opened = shell.ActiveDocument!;
        Assert.Equal(caller, opened.State.Path);
        Assert.Equal(Caller.IndexOf("Save", StringComparison.Ordinal), opened.State.CaretOffset);
        await WaitForAsync(() => opened.HasAnalyzed);
        Assert.Single(Errors());
        Assert.Contains(opened.Diagnostics, diagnostic => diagnostic.Id == "CS1061");
        await shell.CloseDocumentAsync(opened);
        Assert.Single(Errors());
        Assert.NotEmpty(counts);
        Assert.All(counts, count => Assert.Equal(1, count));

        WorkspaceDiagnostic[] Errors() => shell.Diagnostics.Where(diagnostic => diagnostic.Severity == "Error").ToArray();
    });

    [Fact]
    public Task ClosingTheSolutionForgetsItsErrors() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        string project = await test.CreateFileAsync("Library.csproj", "<Project Sdk='Microsoft.NET.Sdk'><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        string store = await test.CreateFileAsync("Store.cs", Store.Replace("Save", "Keep", StringComparison.Ordinal));
        await test.CreateFileAsync("Caller.cs", Caller);
        Assert.Equal(0, (await new BuildService().RunAsync(new(project, BuildOperation.Restore))).ExitCode);
        await shell.LoadWorkspaceAsync(project);
        // Opening one file of a project is enough to learn what is wrong in the others.
        await shell.OpenDocumentAsync(store);
        await WaitForAsync(() => shell.Diagnostics.Any(diagnostic => diagnostic.Id == "CS1061"));
        await test.Workspace.UnloadAsync();
        await WaitForAsync(() => shell.Diagnostics.All(diagnostic => diagnostic.Id != "CS1061"));
        Assert.Equal("", shell.ProjectErrors.Status);
    });

    private static async Task WaitForAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        while (!condition()) await Task.Delay(20, timeout.Token);
    }
}
