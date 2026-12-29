using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;

namespace WpfStudio.Shell.Tests;

public sealed class OpenPathsTests
{
    [Fact]
    public async Task ASolutionOrProjectIsOpenedAndTheRestAreFiles()
    {
        await using var test = new ShellTestContext();
        var solution = Path.GetFullPath(await test.CreateFileAsync("shop/Shop.slnx", "<Solution />"));
        var project = Path.GetFullPath(await test.CreateFileAsync("shop/app/App.csproj", "<Project />"));
        var code = await test.CreateFileAsync("shop/app/A.cs", "class A;");
        await test.CreateFileAsync("notes/a.txt", "a");
        var shop = Path.GetDirectoryName(solution)!;
        var notes = Path.Combine(Path.GetDirectoryName(shop)!, "notes");

        Assert.Equal((solution, 1), Of(OpenPaths.Plan([code, solution], null, [])));
        // A folder stands for the solution nearest to its top.
        Assert.Equal((solution, 0), Of(OpenPaths.Plan([shop], null, [])));
        Assert.Equal((project, 0), Of(OpenPaths.Plan([Path.GetDirectoryName(project)!], null, [])));

        // What is open already, or belongs to it, opens as text, and its folder has nothing to add.
        Assert.Equal((null, 2), Of(OpenPaths.Plan([solution, project], solution, [project])));
        Assert.Equal((null, 0), Of(OpenPaths.Plan([shop], solution, [project])));

        var nothing = OpenPaths.Plan([notes, Path.Combine(notes, "gone.txt")], null, []);
        Assert.Equal((null, 0), Of(nothing));
        Assert.Equal("There is no solution or project in notes. gone.txt was not found.", nothing.Note);

        static (string?, int) Of(OpenPaths plan) => (plan.Workspace, plan.Files.Count);
    }

    [Fact]
    public async Task FilesDroppedOnTheWindowOpenInTabs()
    {
        await using var test = new ShellTestContext();
        string[] files = [await test.CreateFileAsync("A.cs", "class A;"), await test.CreateFileAsync("notes.txt", "a")];
        await test.Shell.OpenPathsCommand.ExecuteAsync(files);
        Assert.Equal(files, test.Shell.Documents.Select(document => document.State.Path));
        Assert.Null(test.Shell.Workspace);
    }

    [Fact]
    public async Task FilesOnTheCommandLineOpenToo()
    {
        await using var test = new ShellTestContext();
        var file = await test.CreateFileAsync("A.cs", "class A;");
        await test.Shell.InitializeAsync(["--unknown", file]);
        Assert.Equal(file, Assert.Single(test.Shell.Documents).State.Path);
    }

    [Fact]
    public async Task TheTaskbarShowsABuildAndThatItFailed()
    {
        await using var test = new ShellTestContext();
        IBuildAndLaunchHost host = test.Shell;
        Assert.Equal(TaskbarState.None, test.Shell.TaskbarState);
        host.BuildStarted();
        Assert.Equal(TaskbarState.Working, test.Shell.TaskbarState);

        var project = await test.CreateFileAsync("Broken.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><Target Name=\"Stop\" BeforeTargets=\"Restore\"><Error Text=\"no\" /></Target></Project>");
        await test.Shell.LoadWorkspaceAsync(project);
        await test.Shell.BuildCommand.ExecuteAsync(null);
        Assert.Equal(TaskbarState.Failed, test.Shell.TaskbarState);
    }
}
