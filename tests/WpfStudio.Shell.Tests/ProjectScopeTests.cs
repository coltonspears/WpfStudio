using System.Collections.ObjectModel;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Working on part of a solution: the project Build project builds, what Run builds first, the picker of projects to load,
/// and unloaded projects in Solution Explorer.
/// </summary>
[Collection(WorkspaceCacheFolder.Collection)]
public sealed class ProjectScopeTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "Shop");
    private static string PathOf(string name) => Path.Combine(Root, name, name + ".csproj");

    private static WorkspaceProject Project(string name, params string[] files) =>
        new(name.ToLowerInvariant(), name, PathOf(name), "net10.0", null, true,
            files.Select(file => new WorkspaceFile(Path.Combine(Root, name, file), Path.GetFileName(file), "Compile")).ToArray());

    [Fact]
    public void ThePickerTicksWhatAChosenProjectNeedsAndCountsWhatWillLoad()
    {
        string app = PathOf("App"), library = PathOf("Library"), core = PathOf("Core"), tools = PathOf("Tools");
        var references = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase) { [app] = [library], [library] = [core], [core] = [], [tools] = [] };
        IReadOnlyList<string>? applied = null;
        var picker = new ProjectLoadPickerViewModel(projects =>
        {
            applied = projects;
            return Task.CompletedTask;
        });

        picker.Open("Shop", Root, [app, library, core, tools], [app], references, startupProject: tools);

        Assert.True(picker.IsOpen);
        Assert.Equal("Choose projects to load from Shop", picker.Title);
        var rows = picker.Projects.ToDictionary(row => row.Name);
        Assert.True(rows["App"].IsChosen);
        Assert.False(rows["Library"].IsChosen);
        Assert.True(rows["Library"].IsLoaded);
        Assert.Equal("Needed by App", rows["Core"].NeededBy);
        Assert.False(rows["Tools"].IsLoaded);
        Assert.Equal("3 of 4 projects will load", picker.Summary);
        Assert.Equal("Library", rows["Library"].Folder);

        // A needed project cannot be left out on its own; ticking another project counts it at once.
        rows["Core"].IsLoaded = false;
        Assert.True(rows["Core"].IsLoaded);
        rows["Tools"].IsLoaded = true;
        Assert.Equal("4 of 4 projects will load", picker.Summary);

        picker.Filter = "lib";
        Assert.Equal(["Library"], picker.Projects.Select(row => row.Name));
        picker.Filter = "zzz";
        Assert.Empty(picker.Projects);
        Assert.NotEmpty(picker.NoMatches);
        picker.Filter = "";

        picker.NoneCommand.Execute(null);
        Assert.Equal(0, picker.LoadCount);
        Assert.Equal("Choose at least one project", picker.Summary);
        Assert.False(picker.ApplyCommand.CanExecute(null));
        Assert.Empty(rows["Core"].NeededBy);

        picker.StartupAndReferencesCommand.Execute(null);
        Assert.Equal(["Tools"], picker.Projects.Where(row => row.IsLoaded).Select(row => row.Name));

        picker.AllCommand.Execute(null);
        Assert.Equal(4, picker.LoadCount);
        picker.NoneCommand.Execute(null);
        rows["App"].IsLoaded = true;
        picker.ApplyCommand.Execute(null);

        Assert.False(picker.IsOpen);
        // Only the chosen project: the load brings what it references.
        Assert.Equal([app], applied);
    }

    [Fact]
    public void WithoutAStartupProjectOnlyTheStartupChoiceIsOff()
    {
        var picker = new ProjectLoadPickerViewModel(_ => Task.CompletedTask);
        picker.Open("Shop", Root, [PathOf("App")], [PathOf("App")], new Dictionary<string, IReadOnlyList<string>>(), startupProject: PathOf("Gone"));
        Assert.False(picker.HasStartupProject);
        Assert.False(picker.StartupAndReferencesCommand.CanExecute(null));
        picker.CancelCommand.Execute(null);
        Assert.False(picker.IsOpen);
    }

    [Fact]
    public void UnloadedProjectsStayInTheTreeGreyedInTheSolutionsOrder()
    {
        var host = new Host { WorkspacePath = Path.Combine(Root, "Shop.slnf") };
        var projects = new ObservableCollection<WorkspaceProject> { Project("Library", "Catalog.cs"), Project("App", "Program.cs") };
        var explorer = new SolutionExplorerViewModel(host, projects, new FakeDesktop(), new FakeDesktop())
        {
            SolutionProjects = [PathOf("App"), PathOf("Tools"), PathOf("Library")],
            SolutionPath = Path.Combine(Root, "Shop.sln")
        };

        explorer.Rebuild(keepState: false);

        var solution = Assert.Single(explorer.Nodes);
        Assert.Equal("Solution 'Shop'", solution.Name);
        Assert.Equal(Path.Combine(Root, "Shop.slnf"), solution.Path);
        Assert.Equal("2 of 3 projects loaded", solution.Detail);
        Assert.Equal(["App", "Tools", "Library"], solution.Children.Select(node => node.Name));
        var tools = solution.Children[1];
        Assert.True(tools.IsUnloaded);
        Assert.False(tools.IsLoadedProject);
        Assert.False(tools.CanBuild);
        Assert.Equal("not loaded", tools.Detail);
        Assert.Empty(tools.Children);
        Assert.True(solution.Children[0].IsLoadedProject);
        Assert.True(solution.IsSolution);
        Assert.True(solution.CanBuild);

        // A filter lists matches only; the count of loaded projects stays.
        explorer.Filter = "Catalog";
        var filtered = Assert.Single(explorer.Nodes);
        Assert.Equal(["Library"], filtered.Children.Select(node => node.Name));
        Assert.Equal("2 of 3 projects loaded", filtered.Detail);

        // Nothing loaded at all still shows the solution, so that its projects can be loaded.
        explorer.Filter = "";
        projects.Clear();
        explorer.Rebuild(keepState: false);
        Assert.Equal(3, Assert.Single(explorer.Nodes).Children.Count(node => node.IsUnloaded));
    }

    [Fact]
    public void AMenuHeaderShowsAnUnderscoreInAProjectName()
    {
        var node = ExplorerNode.ForUnloadedProject(Path.Combine(Root, "My_App", "My_App.csproj"));
        Assert.Equal("My__App", node.MenuName);
    }

    [Fact]
    public async Task BuildProjectBuildsTheProjectOfTheActiveFileThenTheSelectedThenTheStartupProject()
    {
        await using var test = new ShellTestContext();
        var shell = test.Shell;
        var appFile = await test.CreateFileAsync(Path.Combine("App", "Program.cs"), "class Program { }");
        var notes = await test.CreateFileAsync("notes.md", "# Notes");
        WorkspaceProject Model(string name, params string[] files) => new(name, name, Path.Combine(test.Root, name, name + ".csproj"), "net10.0", null, name == "Tools",
            files.Select(file => new WorkspaceFile(file, Path.GetFileName(file), "Compile")).ToArray());
        WorkspaceProject app = Model("App", appFile), library = Model("Library"), tools = Model("Tools");

        Assert.Null(shell.CurrentProject);
        Assert.Equal("Build project", shell.BuildCurrentProjectHeader);
        Assert.False(shell.BuildCurrentProjectCommand.CanExecute(null));

        foreach (var project in new[] { app, library, tools }) shell.Projects.Add(project);
        shell.StartupProject = tools;
        Assert.Same(tools, shell.CurrentProject);
        Assert.Equal("Build Tools", shell.BuildCurrentProjectHeader);
        Assert.Equal("Clean Tools", shell.CleanCurrentProjectHeader);
        Assert.True(shell.BuildCurrentProjectCommand.CanExecute(null));
        Assert.True(shell.BuildStartupProjectCommand.CanExecute(null));

        shell.Explorer.SelectedNode = ExplorerNode.ForProject(library);
        Assert.Same(library, shell.CurrentProject);
        Assert.Equal("Rebuild Library", shell.RebuildCurrentProjectHeader);
        Assert.True(shell.BuildProjectOnlyCommand.CanExecute(null));

        await shell.OpenDocumentAsync(appFile);
        Assert.Same(app, shell.CurrentProject);
        Assert.Contains("App and the projects it references", shell.CurrentProjectToolTip);

        // A file no project holds falls back to the selection.
        await shell.OpenDocumentAsync(notes);
        Assert.Same(library, shell.CurrentProject);

        // An unloaded project is not built on its own, nor alone.
        shell.Explorer.SelectedNode = ExplorerNode.ForUnloadedProject(Path.Combine(test.Root, "Gone", "Gone.csproj"));
        Assert.Same(tools, shell.CurrentProject);
        Assert.False(shell.BuildProjectOnlyCommand.CanExecute(null));
    }

    [Fact]
    public async Task WhatRunBuildsFirstIsSavedAndRestored()
    {
        await using (var test = new ShellTestContext())
        {
            await test.Shell.InitializeAsync([]);
            Assert.Equal(BuildBeforeRun.StartupProjectAndReferences, test.Shell.BuildBeforeRun);
            Assert.Equal([BuildBeforeRun.StartupProjectAndReferences, BuildBeforeRun.StartupProjectOnly, BuildBeforeRun.Nothing], ShellViewModel.BuildBeforeRunChoices.Select(choice => choice.Value));
            test.Shell.BuildBeforeRun = BuildBeforeRun.StartupProjectOnly;
            await test.Shell.TryCloseAsync();
            var settings = await new SettingsStore(Path.Combine(test.Root, "state")).LoadAsync();
            Assert.Equal(BuildBeforeRun.StartupProjectOnly, settings.Debugging.BuildBeforeRun);
        }
        await using (var test = new ShellTestContext())
        {
            var store = new SettingsStore(Path.Combine(test.Root, "state"));
            await store.SaveAsync(new StudioSettings { Debugging = new() { BuildBeforeRun = BuildBeforeRun.Nothing } });
            await test.Shell.InitializeAsync([]);
            Assert.Equal(BuildBeforeRun.Nothing, test.Shell.BuildBeforeRun);
        }
    }

    [Fact]
    public async Task UnloadingAndLoadingAProjectEditsTheChoiceKeptForTheSolution()
    {
        await using var test = new ShellTestContext();
        var previous = Environment.GetEnvironmentVariable("WPFSTUDIO_WORKSPACE_CACHE");
        Environment.SetEnvironmentVariable("WPFSTUDIO_WORKSPACE_CACHE", Path.Combine(test.Root, "cache"));
        try
        {
            var solution = await test.CreateFileAsync("Shop.slnx", "<Solution><Project Path=\"App/App.csproj\" /><Project Path=\"Library/Library.csproj\" /><Project Path=\"Tools/Tools.csproj\" /></Solution>");
            // Full paths, so that the separators are the ones the shell reports on Windows.
            var app = Path.GetFullPath(await test.CreateFileAsync("App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup><ProjectReference Include=\"..\\Library\\Library.csproj\" /></ItemGroup></Project>"));
            var library = Path.GetFullPath(await test.CreateFileAsync("Library/Library.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>"));
            var tools = Path.GetFullPath(await test.CreateFileAsync("Tools/Tools.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>"));
            foreach (var project in new[] { app, tools }) Assert.Equal(0, (await new BuildService().RunAsync(new(project, BuildOperation.Restore))).ExitCode);
            var choices = new WorkspaceStateStore<string>("loaded-projects", Path.Combine(test.Root, "state"));
            var shell = test.Shell;
            await shell.LoadWorkspaceAsync(solution);
            Assert.Equal(3, shell.Projects.Count);
            Assert.False(shell.IsPartiallyLoaded);
            Assert.True(shell.CanChooseProjects);
            ExplorerNode Node(string path) => shell.Explorer.Nodes.Single().Children.Single(node => node.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

            // App references Library, so Library stays.
            shell.Explorer.SelectedNode = Node(library);
            await shell.UnloadProjectCommand.ExecuteAsync(null);
            Assert.Contains("Library stays loaded because App references it", shell.Status);
            Assert.Equal(3, shell.Projects.Count);

            shell.Explorer.SelectedNode = Node(tools);
            await shell.UnloadProjectCommand.ExecuteAsync(null);
            Assert.Equal([app, library], shell.Projects.Select(project => project.ProjectPath).Order(StringComparer.Ordinal));
            Assert.Equal([app, library], shell.ChosenProjects);
            Assert.Equal([app, library], await choices.LoadAsync(solution));
            Assert.True(shell.IsPartiallyLoaded);
            Assert.Equal("2 of 3 projects loaded", shell.Explorer.Nodes.Single().Detail);
            Assert.True(Node(tools).IsUnloaded);
            Assert.StartsWith("2 of 3 projects loaded", shell.WorkspaceSummary);

            // Saved as a filter, the loaded projects are what it lists.
            var filter = Path.Combine(test.Root, "Part.slnf");
            test.Dialogs.SavePaths.Enqueue(filter);
            await shell.SaveSolutionFilterCommand.ExecuteAsync(null);
            Assert.Equal([app, library], ProjectDiscovery.ReadLayout(filter).Chosen);

            // Loading every project again is no choice at all: the solution decides.
            shell.Explorer.SelectedNode = Node(tools);
            await shell.LoadProjectCommand.ExecuteAsync(null);
            Assert.Equal(3, shell.Projects.Count);
            Assert.Null(shell.ChosenProjects);
            Assert.Empty(await choices.LoadAsync(solution));
            Assert.False(shell.IsPartiallyLoaded);
        }
        finally
        {
            Environment.SetEnvironmentVariable("WPFSTUDIO_WORKSPACE_CACHE", previous);
        }
    }

    [Fact]
    public async Task AnEditOfWhatAnUnloadedProjectCanUseAsksFirstAndSaysWhatItLeavesOut()
    {
        await using var test = new ShellTestContext();
        var previous = Environment.GetEnvironmentVariable("WPFSTUDIO_WORKSPACE_CACHE");
        Environment.SetEnvironmentVariable("WPFSTUDIO_WORKSPACE_CACHE", Path.Combine(test.Root, "cache"));
        try
        {
            var solution = await test.CreateFileAsync("Shop.slnx", "<Solution><Project Path=\"App/App.csproj\" /><Project Path=\"Library/Library.csproj\" /><Project Path=\"Tools/Tools.csproj\" /></Solution>");
            var app = Path.GetFullPath(await test.CreateFileAsync("App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup><ProjectReference Include=\"..\\Library\\Library.csproj\" /></ItemGroup></Project>"));
            var library = Path.GetFullPath(await test.CreateFileAsync("Library/Library.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>"));
            var tools = Path.GetFullPath(await test.CreateFileAsync("Tools/Tools.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>"));
            foreach (var project in new[] { app, tools }) Assert.Equal(0, (await new BuildService().RunAsync(new(project, BuildOperation.Restore))).ExitCode);
            var shell = test.Shell;
            await shell.LoadWorkspaceAsync(solution);
            shell.Explorer.SelectedNode = shell.Explorer.Nodes.Single().Children.Single(node => node.Path.Equals(app, StringComparison.OrdinalIgnoreCase));
            await shell.UnloadProjectCommand.ExecuteAsync(null);
            Assert.Equal([library, tools], shell.Projects.Select(project => project.ProjectPath).Order(StringComparer.Ordinal));

            WorkspaceEditResult Changing(string project) => new([], [], ApiChanges: [new(project, ["Catalog.Count()"])]);
            // App uses Library, and is not loaded.
            var note = await shell.UnloadedProjectsNoteAsync(Changing(library));
            Assert.NotNull(note);
            Assert.Contains("App is not loaded", note);
            Assert.Contains("Catalog.Count()", note);
            // Nothing unloaded uses Tools, and an edit of private or local symbols changes nothing another project can use.
            Assert.Null(await shell.UnloadedProjectsNoteAsync(Changing(tools)));
            Assert.Null(await shell.UnloadedProjectsNoteAsync(new([], [], ApiChanges: [])));

            // Declined: nothing is changed, and the status says why.
            test.Dialogs.Confirmations.Enqueue(false);
            Assert.Null(await shell.ConfirmUnloadedProjectsAsync("Rename symbol", Changing(library)));
            Assert.StartsWith("Not changed: App is not loaded", shell.Status);
            // Accepted: the note goes with the edit, to its preview and its status.
            test.Dialogs.Confirmations.Enqueue(true);
            Assert.Equal(note, await shell.ConfirmUnloadedProjectsAsync("Rename symbol", Changing(library)));
            Assert.Equal("", await shell.ConfirmUnloadedProjectsAsync("Rename symbol", Changing(tools)));
        }
        finally
        {
            Environment.SetEnvironmentVariable("WPFSTUDIO_WORKSPACE_CACHE", previous);
        }
    }

    private sealed class Host : ISolutionExplorerHost
    {
        public string? WorkspacePath { get; set; }
        public string? StartupProjectPath => null;
        public void SetStartupProject(WorkspaceProject project) { }

        public event Action? DocumentsChanged
        {
            add { }
            remove { }
        }

        public IReadOnlyList<string> WorkspaceFiles => [];
        public IReadOnlyList<string> OpenDocumentPaths => [];
        public IReadOnlyDictionary<string, string> OpenDocumentTexts() => new Dictionary<string, string>();
        public (string Path, int Line)? ActiveLocation => null;
        public string? SelectedExplorerFile => null;
        public IUserDialogService Dialogs => new FakeDialogs();
        public CancellationToken Lifetime => CancellationToken.None;
        public Task GuardAsync(Func<Task> action) => action();
        public void ReportStatus(string status) { }
        public Task NavigateAsync(string path, int line, int column) => Task.CompletedTask;
        public Task OpenDocumentAsync(string path) => Task.CompletedTask;
        public Task<bool> CloseDocumentAsync(string path) => Task.FromResult(true);
    }
}
