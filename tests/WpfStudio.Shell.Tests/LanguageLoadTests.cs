using Microsoft.Extensions.DependencyInjection;
using WpfStudio.App.ViewModels;
using WpfStudio.Core;
using WpfStudio.Core.Updates;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Opening a workspace shows its projects, frees the shell and brings the language services in behind it. Most of these open a
/// project MSBuild never finishes reading, so whatever they see works without the worker's model.
/// </summary>
public sealed class LanguageLoadTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    [Fact]
    public Task TheProjectAndItsFilesCanBeUsedWhileLanguageServicesLoad() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var project = await CreateHangingProjectAsync(test, "Hang");
        var source = await test.CreateFileAsync(Path.Combine("Hang", "Store.cs"), "namespace Hang; public sealed class Store { }");

        await test.Shell.OpenRecentCommand.ExecuteAsync(project).WaitAsync(Patience);

        Assert.False(test.Shell.IsBusy);
        Assert.True(test.Shell.IsLoadingLanguageServices);
        Assert.True(test.Shell.CancelOperationCommand.CanExecute(null));
        Assert.True(test.Shell.BuildCommand.CanExecute(null));
        Assert.Equal(project, test.Shell.Workspace?.Path);
        Assert.Equal("Hang", test.Shell.StartupProject?.Name);
        Assert.Equal(ExplorerNodeKind.Project, Assert.Single(test.Shell.Explorer.Nodes).Kind);
        Assert.Contains(source, Assert.Single(test.Shell.Projects).Files.Select(file => file.Path));

        await test.Shell.OpenDocumentAsync(source);
        var editor = test.Shell.ActiveDocument!;
        await editor.RefreshAnalysisAsync();
        // The rows for the counts keep their place instead of appearing later and moving the code.
        Assert.True(editor.AwaitsCodeLens);
        Assert.False(editor.CodeLensFailed);
        await test.Shell.GoToDefinitionCommand.ExecuteAsync(null);
        Assert.Contains("still loading", test.Shell.Status);
        Assert.True(await test.Shell.CloseDocumentAsync(editor).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(test.Shell.IsLoadingLanguageServices);
    });

    /// <summary>A file reopened with its solution is drawn before the worker can say which types it has.</summary>
    [Fact]
    public async Task TheNavigationBarListsTheTypesOnceTheLanguageServicesAreThere()
    {
        await using var test = new ShellTestContext();
        var project = await CreateProjectAsync(test);
        var source = await test.CreateFileAsync(Path.Combine("App", "Store.cs"), "namespace App; public sealed class Store { }");
        Assert.Equal(0, (await new BuildService().RunAsync(new(project, WpfStudio.Contracts.BuildOperation.Restore))).ExitCode);
        await test.Shell.OpenDocumentAsync(source);
        var editor = test.Shell.ActiveDocument!;
        editor.AttachNavigation(); // What the bar above the editor does when it is shown.
        await Task.Delay(300);
        Assert.Empty(editor.NavigationTypes);

        await test.Workspace.LoadAsync(new(project));

        for (var waited = 0; editor.NavigationTypes.Count == 0 && waited < 600; waited++) await Task.Delay(50);
        Assert.Equal("Store", Assert.Single(editor.NavigationTypes).Name);
        editor.DetachNavigation();
    }

    [Fact]
    public Task StoppingTheLoadKeepsTheWorkspaceOpenAndSaysWhatIsMissing() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var project = await CreateHangingProjectAsync(test, "Hang");
        await test.Shell.OpenRecentCommand.ExecuteAsync(project).WaitAsync(Patience);

        test.Shell.CancelOperationCommand.Execute(null);
        await UntilAsync(() => !test.Shell.IsLoadingLanguageServices);

        Assert.Contains("Loading cancelled", test.Shell.Status);
        Assert.Equal(project, test.Shell.Workspace?.Path);
        Assert.Single(test.Shell.Projects);
        Assert.False(test.Workspace.IsLoading);
        Assert.False(test.Workspace.IsConnected);
        Assert.False(test.Shell.CancelOperationCommand.CanExecute(null));
        Assert.True(test.Shell.ReloadWorkspaceCommand.CanExecute(null));
    });

    [Fact]
    public Task ClosingTheSolutionEndsItsLoadWithoutAWord() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var project = await CreateHangingProjectAsync(test, "Hang");
        await test.Shell.OpenRecentCommand.ExecuteAsync(project).WaitAsync(Patience);

        await test.Shell.CloseSolutionCommand.ExecuteAsync(null).WaitAsync(Patience);
        await Task.Delay(200);

        Assert.Equal("Closed Hang.csproj", test.Shell.Status);
        Assert.Null(test.Shell.Workspace);
        Assert.Empty(test.Shell.Projects);
        Assert.False(test.Shell.IsLoadingLanguageServices);
        Assert.False(test.Workspace.IsLoading);
    });

    [Fact]
    public Task AnotherWorkspaceTakesThePlaceOfOneThatIsStillLoading() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var hanging = await CreateHangingProjectAsync(test, "Hang");
        var project = await test.CreateFileAsync(Path.Combine("Shop", "Shop.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        await test.CreateFileAsync(Path.Combine("Shop", "Order.cs"), "namespace Shop; public sealed class Order { }");
        await test.Shell.OpenRecentCommand.ExecuteAsync(hanging).WaitAsync(Patience);

        await test.Shell.LoadWorkspaceAsync(project).WaitAsync(TimeSpan.FromSeconds(90));

        Assert.Equal(project, test.Shell.Workspace?.Path);
        Assert.Equal("Shop", Assert.Single(test.Shell.Projects).Name);
        Assert.False(test.Shell.IsLoadingLanguageServices);
        Assert.True(test.Workspace.IsConnected);
        Assert.Contains(await test.Workspace.SearchSymbolsAsync(new("Order")), symbol => symbol.Name == "Order");
    });

    [Fact]
    public async Task ALoadThatFailsLeavesTheProjectsToBrowseAndReportsWhy()
    {
        await using var test = new ShellTestContext(configure: WithoutAWorker);
        var project = await CreateProjectAsync(test);

        await Assert.ThrowsAnyAsync<Exception>(() => test.Shell.LoadWorkspaceAsync(project));

        Assert.False(test.Shell.IsBusy);
        Assert.False(test.Shell.IsLoadingLanguageServices);
        Assert.Equal(project, test.Shell.Workspace?.Path);
        Assert.Single(test.Shell.Projects);
    }

    [Fact]
    public async Task ASolutionShowsItsFoldersBeforeTheLanguageServicesAreThere()
    {
        await using var test = new ShellTestContext(configure: WithoutAWorker);
        await CreateProjectAsync(test);
        var solution = await test.CreateFileAsync("Shop.slnx", "<Solution><Folder Name=\"/src/\"><Project Path=\"App/App.csproj\" /></Folder></Solution>");

        await Assert.ThrowsAnyAsync<Exception>(() => test.Shell.LoadWorkspaceAsync(solution));

        var folder = Assert.Single(Assert.Single(test.Shell.Explorer.Nodes).Children);
        Assert.Equal(("src", ExplorerNodeKind.SolutionFolder), (folder.Name, folder.Kind));
        Assert.Equal("App", Assert.Single(folder.Children).Name);
    }

    [Fact]
    public async Task AFileThatIsNoSolutionLeavesNothingOpen()
    {
        await using var test = new ShellTestContext(configure: WithoutAWorker);
        var solution = await test.CreateFileAsync("Broken.slnx", "<Solution><Project");

        await Assert.ThrowsAnyAsync<Exception>(() => test.Shell.LoadWorkspaceAsync(solution));

        Assert.Null(test.Shell.Workspace);
        Assert.Empty(test.Shell.Projects);
        Assert.False(test.Shell.IsBusy);
        Assert.False(test.Shell.IsLoadingLanguageServices);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public async Task AStartReopensTheLastSolutionOnlyWhenAskedToOrAfterAnUpdate(bool reopen, bool updated, bool opens)
    {
        await using var test = new ShellTestContext(configure: WithoutAWorker);
        var project = await CreateProjectAsync(test);
        await new SettingsStore(Path.Combine(test.Root, "state")).SaveAsync(new StudioSettings
        {
            WorkspacePath = project,
            RecentWorkspaces = [project],
            ReopenLastWorkspace = reopen
        });

        await test.Shell.InitializeAsync(updated ? [UpdateCommandLine.UpdatedFromOption, "0.0.9"] : []);

        Assert.Equal(opens ? project : null, test.Shell.Workspace?.Path);
        Assert.Equal(reopen, test.Shell.ReopenLastWorkspace);
        Assert.Equal([project], test.Shell.RecentWorkspaces);
    }

    [Fact]
    public async Task TheStartUpChoiceIsSaved()
    {
        await using var test = new ShellTestContext();
        await test.Shell.InitializeAsync([]);
        Assert.False(test.Shell.ReopenLastWorkspace);

        test.Shell.ReopenLastWorkspace = true;
        await test.Shell.TryCloseAsync();

        Assert.True((await new SettingsStore(Path.Combine(test.Root, "state")).LoadAsync()).ReopenLastWorkspace);
    }

    private static void WithoutAWorker(IServiceCollection services) => services.AddSingleton(new WorkspaceClient(Path.Combine(Path.GetTempPath(), "no-such-host.dll")));

    private static async Task<string> CreateProjectAsync(ShellTestContext test)
    {
        await test.CreateFileAsync(Path.Combine("App", "Program.cs"), "System.Console.WriteLine();");
        return await test.CreateFileAsync(Path.Combine("App", "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
    }

    private static Task<string> CreateHangingProjectAsync(ShellTestContext test, string name) => test.CreateFileAsync(Path.Combine(name, name + ".csproj"), """
        <Project Sdk="Microsoft.NET.Sdk" InitialTargets="Hang">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
          <Target Name="Hang"><Exec Command="ping -n 300 127.0.0.1 &gt; nul" /></Target>
        </Project>
        """);
}
