using Microsoft.Extensions.DependencyInjection;
using WpfStudio.App.Features.LaunchSets;
using WpfStudio.Contracts;
using WpfStudio.Core.Run.LaunchSets;
using WpfStudio.Runtime.Debugging;

namespace WpfStudio.Shell.Tests;

/// <summary>Several startup projects: choosing a launch set from the startup dropdown, the one-debugger rule, and what Run and Debug start.</summary>
public sealed class LaunchSetShellTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(2);

    private static async Task UntilAsync(Func<bool> condition)
    {
        using var patience = new CancellationTokenSource(Patience);
        while (!condition()) await Task.Delay(20, patience.Token);
    }

    /// <summary>The saved file's text, or empty while the store is writing it: a read that meets the writer fails, and the wait asks again.</summary>
    private static string SavedText(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (IOException)
        {
            return "";
        }
    }

    /// <summary>
    /// A solution with three programs and a library. The project files need not exist: nothing here builds or evaluates them.
    /// No startup project is chosen, since choosing one evaluates it in the background and writes the status bar.
    /// </summary>
    private static (WorkspaceProject Api, WorkspaceProject Client, WorkspaceProject Worker) Open(ShellTestContext test)
    {
        WorkspaceProject Project(string name, bool executable = true) =>
            new(name, name, Path.Combine(test.Root, "src", name, name + ".csproj"), "net10.0", null, executable, []);
        var (api, client, worker, library) = (Project("Api"), Project("Client"), Project("Worker"), Project("Shared", executable: false));
        test.Shell.Workspace = new(Path.Combine(test.Root, "App.sln"), "Test", [api, client, worker, library], []);
        foreach (var project in test.Shell.Workspace.Projects) test.Shell.Projects.Add(project);
        return (api, client, worker);
    }

    private static async Task ChooseAsync(ShellTestContext test, LaunchSet set)
    {
        await new LaunchSetStore(Path.Combine(test.Root, "state")).SaveAsync(test.Shell.Workspace!.Path, LaunchSetDocument.Empty.SaveAndChoose(set));
        // Read again, as opening the solution does.
        await test.Shell.LaunchSets.SetWorkspaceAsync(null);
        await test.Shell.LaunchSets.SetWorkspaceAsync(test.Shell.Workspace.Path);
        Assert.Equal(set.Name, test.Shell.LaunchSets.Chosen?.Name);
    }

    [Fact]
    public async Task ChoosingSeveralProjectsFromTheDropdownSavesTheSetAndShowsItsName()
    {
        await using var test = new ShellTestContext();
        var (api, _, _) = Open(test);
        await test.CreateFileAsync("src/Api/Properties/launchSettings.json", """
            { "profiles": { "https": { "commandName": "Project" }, "IIS Express": { "commandName": "IISExpress" }, "Seeded": { "commandName": "Project" } } }
            """);
        var choices = test.Shell.StartupChoices;
        Assert.Equal(["Api", "Client", "Worker", "Shared", "Several projects…"], choices.Select(choice => choice is WorkspaceProject project ? project.Name : choice.ToString()));
        Assert.Null(test.Shell.StartupChoice);

        test.Shell.StartupChoice = choices[^1];
        await UntilAsync(() => test.Shell.LaunchSets.IsOpen);

        // The dropdown goes on showing what Run starts.
        Assert.Null(test.Shell.StartupChoice);
        var editor = test.Shell.LaunchSets;
        Assert.Equal(["Api", "Client", "Worker"], editor.Rows.Select(row => row.Name));
        Assert.All(editor.Rows, row => Assert.Equal(LaunchAction.None, row.Action));
        Assert.Equal("Set at least one project to Start or Start without debugging.", editor.Problem);
        Assert.False(editor.ApplyCommand.CanExecute(null));
        Assert.Equal(["https", "Seeded"], editor.Rows[0].Profiles);
        Assert.Equal("https", editor.Rows[0].LaunchProfile);
        Assert.False(editor.Rows[1].HasProfiles);
        Assert.Equal(Path.Combine("src", "Api"), editor.Rows[0].Folder);

        editor.Rows[1].Action = LaunchAction.Start;
        editor.Rows[0].Action = LaunchAction.StartWithoutDebugging;
        editor.Rows[0].LaunchProfile = "Seeded";
        editor.MoveDownCommand.Execute(editor.Rows[1]);
        editor.MoveUpCommand.Execute(editor.Rows[0]);
        Assert.Equal(["Api", "Worker", "Client"], editor.Rows.Select(row => row.Name));
        Assert.Equal("", editor.Problem);
        Assert.Equal("Use Api + Client", editor.ApplyLabel);
        editor.Name = "Api and client";
        await editor.ApplyCommand.ExecuteAsync(null);

        Assert.False(editor.IsOpen);
        Assert.Equal("Api and client", editor.Chosen?.Name);
        var shown = Assert.IsType<StartupSetChoice>(test.Shell.StartupChoice);
        Assert.Equal("Api and client", shown.Name);
        Assert.Equal(["Api", "Client", "Worker", "Shared", "Api and client", "Several projects…"], choices.Select(choice => choice is WorkspaceProject project ? project.Name : choice.ToString()));
        Assert.Contains("Run and Debug start Api and client: Api and Client, with the debugger on Client", test.Shell.Status);
        var saved = await new LaunchSetStore(Path.Combine(test.Root, "state")).LoadAsync(test.Shell.Workspace!.Path);
        Assert.Equal("Api and client", saved.Chosen);
        Assert.Equal([new LaunchSetEntry("src/Api/Api.csproj", LaunchAction.StartWithoutDebugging, "Seeded"), new LaunchSetEntry("src/Worker/Worker.csproj"), new LaunchSetEntry("src/Client/Client.csproj", LaunchAction.Start)],
            saved.ChosenSet!.Entries);

        // Choosing one project leaves the set, which stays saved for later.
        test.Shell.StartupChoice = api;
        await UntilAsync(() => SavedText(Path.Combine(test.Root, "state", LaunchSetStore.FileName)).Contains("\"Chosen\": null", StringComparison.Ordinal));
        Assert.Null(test.Shell.LaunchSets.Chosen);
        Assert.Same(api, test.Shell.StartupProject);
        Assert.Same(api, test.Shell.StartupChoice);
        Assert.DoesNotContain(choices, choice => choice is StartupSetChoice { OpensEditor: false });

        // Reopened, the editor shows the saved set again.
        await test.Shell.ChooseStartupProjectsCommand.ExecuteAsync(null);
        Assert.Equal("Api and client", editor.SelectedSavedSet);
        Assert.Equal(["Api", "Worker", "Client"], editor.Rows.Select(row => row.Name));
        editor.CancelCommand.Execute(null);
        Assert.False(editor.IsOpen);
    }

    [Fact]
    public async Task OnlyOneProjectMayStartWithTheDebugger()
    {
        await using var test = new ShellTestContext();
        Open(test);
        var plumbing = new FakePlumbing();
        test.Shell.LaunchSetPlumbing = plumbing;

        await test.Shell.ChooseStartupProjectsCommand.ExecuteAsync(null);
        var editor = test.Shell.LaunchSets;
        editor.Rows[0].Action = LaunchAction.Start;
        Assert.Equal("", editor.Problem);
        editor.Rows[1].Action = LaunchAction.Start;

        Assert.Contains("Only one project can start with the debugger", editor.Problem);
        Assert.Contains("Api and Client are set to Start", editor.Problem);
        Assert.False(editor.ApplyCommand.CanExecute(null));
        editor.Rows[1].Action = LaunchAction.StartWithoutDebugging;
        Assert.Equal("", editor.Problem);
        Assert.True(editor.ApplyCommand.CanExecute(null));
        editor.CancelCommand.Execute(null);

        // A set edited by hand is checked again when it starts, before anything is built.
        await ChooseAsync(test, new("Two debugged", [new("src/Api/Api.csproj", LaunchAction.Start), new("src/Worker/Worker.csproj", LaunchAction.Start)]));
        await test.Shell.DebugCommand.ExecuteAsync(null);

        Assert.StartsWith("Two debugged cannot start: Only one project can start with the debugger", test.Shell.Status);
        Assert.Empty(plumbing.Calls);
        Assert.False(test.Shell.IsBusy);
    }

    [Fact]
    public async Task RunStartsEachEntryInOrderAndStopEndsThemAll()
    {
        await using var test = new ShellTestContext();
        Open(test);
        var plumbing = new FakePlumbing();
        test.Shell.LaunchSetPlumbing = plumbing;
        await ChooseAsync(test, new("Everything", [new("src/Worker/Worker.csproj", LaunchAction.StartWithoutDebugging, "Fast"), new("src/Api/Api.csproj"), new("src/Client/Client.csproj", LaunchAction.Start)]));

        var running = test.Shell.RunCommand.ExecuteAsync(null);
        await UntilAsync(() => plumbing.Snapshot().Count == 3);

        Assert.Equal(["build App(Worker,Client)", "run Worker", "run Client"], plumbing.Snapshot());
        var worker = plumbing.Requests.Single(request => request.Operation == BuildOperation.Run && request.Path.EndsWith("Worker.csproj", StringComparison.Ordinal));
        Assert.True(worker.NoBuild);
        Assert.Equal("Fast", worker.LaunchProfile);
        Assert.Equal("net10.0", worker.TargetFramework);
        Assert.True(test.Shell.IsBusy);
        await UntilAsync(() => test.Shell.Status == "Running Worker and Client");
        Assert.Contains("[Worker] hello from Worker", test.Shell.Output);
        Assert.Contains("[Client] hello from Client", test.Shell.Output);

        plumbing.Exit("Worker", 0);
        await UntilAsync(() => test.Shell.Status == "Worker exited with code 0 · still running: Client");
        Assert.Contains("[Worker] exited with code 0", test.Shell.Output);
        Assert.True(test.Shell.IsBusy);

        test.Shell.CancelOperationCommand.Execute(null);
        await running.WaitAsync(Patience);

        Assert.Equal("Stopped Everything", test.Shell.Status);
        Assert.Contains("[Client] was stopped", test.Shell.Output);
        Assert.False(test.Shell.IsBusy);
        Assert.True(test.Shell.RunCommand.ExecutionTask!.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task StopDebuggingEndsAllOfThem()
    {
        await using var test = new ShellTestContext();
        Open(test);
        var plumbing = new FakePlumbing();
        test.Shell.LaunchSetPlumbing = plumbing;
        await ChooseAsync(test, new("Pair", [new("src/Api/Api.csproj", LaunchAction.StartWithoutDebugging), new("src/Worker/Worker.csproj", LaunchAction.StartWithoutDebugging)]));

        var running = test.Shell.RunCommand.ExecuteAsync(null);
        await UntilAsync(() => plumbing.Snapshot().Count == 3);
        await test.Shell.Debugger.StopCommand.ExecuteAsync(null);
        await running.WaitAsync(Patience);

        Assert.Equal("Stopped Pair", test.Shell.Status);
        Assert.Contains("[Api] was stopped", test.Shell.Output);
        Assert.Contains("[Worker] was stopped", test.Shell.Output);
        Assert.False(test.Shell.IsBusy);
    }

    [Fact]
    public async Task StartDebuggingPutsTheDebuggerOnTheStartEntryAndRunsTheOthersWithoutIt()
    {
        var adapter = Path.Combine(Path.GetTempPath(), "WpfStudio-adapter-" + Guid.NewGuid().ToString("N") + ".exe");
        await File.WriteAllTextAsync(adapter, "");
        try
        {
            await using var test = new ShellTestContext(configure: services => services.AddSingleton<IDebugAdapterProvider>(new FakeAdapter(adapter)));
            Open(test);
            var plumbing = new FakePlumbing();
            test.Shell.LaunchSetPlumbing = plumbing;
            await ChooseAsync(test, new("Debug client", [new("src/Api/Api.csproj", LaunchAction.StartWithoutDebugging), new("src/Client/Client.csproj", LaunchAction.Start, "Local")]));

            var running = test.Shell.DebugCommand.ExecuteAsync(null);
            await UntilAsync(() => plumbing.Snapshot().Count == 4);

            Assert.Equal(["build App(Api,Client)", "run Api", "resolve Client with Local", "debug Client"], plumbing.Snapshot());
            Assert.Contains("[Client] Started with the debugger", test.Shell.Output);
            Assert.DoesNotContain(plumbing.Requests, request => request.Operation == BuildOperation.Run && request.Path.EndsWith("Client.csproj", StringComparison.Ordinal));

            // Start debugging hands F5 back once everything has started; Cancel running operation ends the set.
            await running.WaitAsync(Patience);
            test.Shell.CancelOperationCommand.Execute(null);
            await UntilAsync(() => !test.Shell.IsBusy);
            Assert.Contains("[Api] was stopped", test.Shell.Output);
        }
        finally
        {
            File.Delete(adapter);
        }
    }

    [Fact]
    public async Task StartDebuggingLeavesF5FreeToContinueWhileTheOthersRun()
    {
        var adapter = Path.Combine(Path.GetTempPath(), "WpfStudio-adapter-" + Guid.NewGuid().ToString("N") + ".exe");
        await File.WriteAllTextAsync(adapter, "");
        try
        {
            await using var test = new ShellTestContext(configure: services => services.AddSingleton<IDebugAdapterProvider>(new FakeAdapter(adapter)));
            Open(test);
            var plumbing = new FakePlumbing();
            test.Shell.LaunchSetPlumbing = plumbing;
            await ChooseAsync(test, new("Debug client", [new("src/Api/Api.csproj", LaunchAction.StartWithoutDebugging), new("src/Client/Client.csproj", LaunchAction.Start)]));

            // Api keeps running, yet the command finishes once both have started, so F5 can continue at a breakpoint.
            await test.Shell.DebugCommand.ExecuteAsync(null).WaitAsync(Patience);
            Assert.Equal(["build App(Api,Client)", "run Api", "resolve Client with ", "debug Client"], plumbing.Snapshot());
            Assert.False(test.Shell.DebugCommand.IsRunning);
            Assert.True(test.Shell.IsBusy);

            // The next F5 cancels the token of the one before; that must not reach the programs of the set.
            await test.Shell.DebugCommand.ExecuteAsync(null).WaitAsync(Patience);
            Assert.True(test.Shell.IsBusy);
            Assert.Equal("Wait for the current workspace operation to finish", test.Shell.Status);
            Assert.DoesNotContain("[Api] was stopped", test.Shell.Output);

            plumbing.Exit("Api", 0);
            await UntilAsync(() => !test.Shell.IsBusy);
            Assert.Contains("[Api] exited with code 0", test.Shell.Output);
        }
        finally
        {
            File.Delete(adapter);
        }
    }

    [Fact]
    public async Task WithoutAChosenSetRunAndDebugStartTheStartupProjectAsBefore()
    {
        await using var test = new ShellTestContext();
        Open(test);
        var plumbing = new FakePlumbing();
        test.Shell.LaunchSetPlumbing = plumbing;
        await ChooseAsync(test, new("Unused", [new("src/Api/Api.csproj", LaunchAction.Start)]));
        await test.Shell.LaunchSets.ChooseAsync(null);
        Assert.Null(test.Shell.StartupChoice);

        // The solution's file does not exist, so the ordinary run stops at once with the build service's message.
        await test.Shell.RunCommand.ExecuteAsync(null);

        Assert.Empty(plumbing.Calls);
        Assert.Equal("Build target does not exist.", test.Shell.Status);
    }

    [Fact]
    public async Task WithNoSavedSetTheEditorStartsFromTheStartupProjectAndOffersEachFramework()
    {
        var root = Path.Combine(Path.GetTempPath(), "WpfStudio-LaunchSetEditor-" + Guid.NewGuid().ToString("N"));
        try
        {
            WorkspaceProject Project(string name) => new(name, name, Path.Combine(root, name, name + ".csproj"), null, null, true, []);
            var (api, client) = (Project("Api"), Project("Client"));
            var statuses = new List<string>();
            var editor = new LaunchSetsViewModel(new LaunchSetStore(Path.Combine(root, "state")),
                (path, _) => Task.FromResult<IReadOnlyList<string>>(path == api.ProjectPath ? ["net8.0", "net10.0"] : ["net10.0"]), statuses.Add);
            await editor.SetWorkspaceAsync(Path.Combine(root, "App.sln"));

            await editor.OpenAsync([api, client], client.ProjectPath);
            await UntilAsync(() => editor.Rows[0].HasFrameworkChoice);

            Assert.True(editor.IsOpen);
            Assert.Equal([LaunchAction.None, LaunchAction.Start], editor.Rows.Select(row => row.Action));
            Assert.Equal("net8.0", editor.Rows[0].TargetFramework);
            Assert.False(editor.Rows[1].HasFrameworkChoice);
            Assert.Null(editor.Rows[1].TargetFramework);
            Assert.Empty(editor.SavedSets);
            Assert.Equal("Use Client", editor.ApplyLabel);
            editor.Rows[0].TargetFramework = "net10.0";
            editor.Rows[0].Action = LaunchAction.StartWithoutDebugging;
            await editor.ApplyCommand.ExecuteAsync(null);

            Assert.Equal("Api + Client", editor.Chosen?.Name);
            Assert.Equal(new LaunchSetEntry("Api/Api.csproj", LaunchAction.StartWithoutDebugging, null, "net10.0"), editor.Chosen!.Entries[0]);
            Assert.Equal(["Run and Debug start Api + Client: Api and Client, with the debugger on Client"], statuses);

            // Deleting the chosen set goes back to the single startup project.
            await editor.OpenAsync([api, client], client.ProjectPath);
            Assert.Equal("Api + Client", editor.SelectedSavedSet);
            await editor.DeleteCommand.ExecuteAsync(null);
            Assert.Null(editor.Chosen);
            Assert.Empty(editor.SavedSets);
            Assert.Null((await new LaunchSetStore(Path.Combine(root, "state")).LoadAsync(Path.Combine(root, "App.sln"))).Chosen);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Records what the launch set asks the run plumbing for. A started program runs until <see cref="Exit"/> or until it is stopped.</summary>
    private sealed class FakePlumbing : ILaunchSetPlumbing
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, TaskCompletionSource<BuildResult>> _exits = [];
        public List<string> Calls { get; } = [];
        public List<BuildRequest> Requests { get; } = [];

        public IReadOnlyList<string> Snapshot()
        {
            lock (_gate) return Calls.ToArray();
        }

        public void Exit(string name, int code)
        {
            lock (_gate) _exits[name].TrySetResult(new BuildResult(code, false, []));
        }

        public Task<BuildResult> RunAsync(BuildRequest request, IProgress<BuildOutputEvent> progress, CancellationToken cancellationToken)
        {
            var name = Path.GetFileNameWithoutExtension(request.Path);
            TaskCompletionSource<BuildResult> exit;
            lock (_gate)
            {
                Requests.Add(request);
                if (request.Operation != BuildOperation.Run)
                {
                    Calls.Add($"build {name}" + (request.Projects is { } projects ? $"({string.Join(",", projects.Select(Path.GetFileNameWithoutExtension))})" : ""));
                    return Task.FromResult(new BuildResult(0, false, []));
                }
                Calls.Add("run " + name);
                exit = _exits[name] = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            cancellationToken.Register(() => exit.TrySetResult(new BuildResult(-1, true, [])));
            progress.Report(new BuildOutputEvent("hello from " + name));
            return exit.Task;
        }

        public Task<ResolvedLaunch> ResolveLaunchAsync(string projectPath, string configuration, string? targetFramework, string? launchProfile, CancellationToken cancellationToken)
        {
            lock (_gate) Calls.Add($"resolve {Path.GetFileNameWithoutExtension(projectPath)} with {launchProfile}");
            return Task.FromResult(new ResolvedLaunch(Path.ChangeExtension(projectPath, ".dll"), Path.GetDirectoryName(projectPath)!, [], new Dictionary<string, string>()));
        }

        public Task DebugAsync(DebugLaunchConfiguration configuration, CancellationToken cancellationToken)
        {
            lock (_gate) Calls.Add("debug " + Path.GetFileNameWithoutExtension(configuration.Program));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAdapter(string path) : IDebugAdapterProvider
    {
        public string Description => "the test adapter";
        public string? Locate() => path;
        public Task<string> InstallAsync(IProgress<string>? progress = null, CancellationToken cancellationToken = default) => Task.FromResult(path);
    }
}
