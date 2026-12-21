using System.Net;
using System.Net.Sockets;
using System.Text;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using WpfStudio.App.Features.Agents;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Agents;
using WpfStudio.Runtime.Terminal;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// The Agents pane with a fake program starter: no agent's program is installed on a build machine, and none is ever
/// started here. What a real pseudoconsole does is covered by the terminal's own tests.
/// </summary>
public sealed class CodingAgentsViewModelTests
{
    private static async Task<(ShellTestContext Context, FakeAgentStarter Starter, CodingAgentsViewModel Agents)> StartAsync()
    {
        var starter = new FakeAgentStarter();
        var context = new ShellTestContext(configure: services => services.AddSingleton<IAgentProcessStarter>(starter));
        // The build machine's own proxy must not show up in the environments these tests compare; ProxyEnvironmentShellTests cover it.
        context.Shell.Network.PassProxyToTerminals = false;
        var agents = context.Shell.CodingAgents;
        await agents.InitializeAsync();
        return (context, starter, agents);
    }

    /// <summary>An agent of the user's own whose program is a file in the test's folder, made the default.</summary>
    private static async Task<AgentItemViewModel> AddFakeAgentAsync(ShellTestContext context, CodingAgentsViewModel agents, string name = "Fake agent")
    {
        var program = await context.CreateFileAsync(Path.Combine("bin", name.Replace(' ', '-') + ".exe"), "");
        agents.NewAgentName = name; agents.NewAgentCommand = program; agents.NewAgentArguments = "--fast";
        agents.AddAgentCommand.Execute(null);
        var item = agents.Agents.Last();
        await WaitAsync(() => item.IsDetected);
        agents.DefaultAgent = item;
        return item;
    }

    private static string DataFolder(ShellTestContext context) => Path.Combine(context.Root, "state");

    private static async Task WaitAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++) await Task.Delay(25);
        Assert.True(condition());
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    [Fact]
    public async Task NewSessionStartsTheDefaultAgentAndStopRestartAndCloseFollowItsProgram()
    {
        var (context, starter, agents) = await StartAsync();
        await using var _ = context;
        var item = await AddFakeAgentAsync(context, agents);
        Assert.True(item.IsInstalled);
        Assert.True(agents.HasInstalledAgent);

        await agents.NewSessionCommand.ExecuteAsync(null);
        var (launch, first) = Assert.Single(starter.Started);
        Assert.Equal(item.Path, launch.Executable);
        Assert.Equal("--fast", launch.Arguments);
        // Nothing is open, so the agent starts in the user's home folder; the tools are off, so it gets neither their arguments nor their variables.
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), launch.WorkingDirectory);
        Assert.Empty(launch.Environment);
        var session = Assert.Single(agents.Sessions);
        Assert.Same(session, agents.SelectedSession);
        Assert.Equal("Fake agent", session.Title);
        Assert.True(session.IsRunning);

        agents.StopCommand.Execute(session);
        Assert.True(first.Terminated);
        await WaitAsync(() => session.IsExited);
        Assert.Equal("Stopped", session.StateText);

        await agents.RestartCommand.ExecuteAsync(session);
        Assert.Equal(2, starter.Started.Count);
        Assert.True(first.Disposed);
        Assert.Same(session, Assert.Single(agents.Sessions));
        Assert.True(session.IsRunning);
        var second = starter.Started[1].Process;
        second.Exit(3);
        await WaitAsync(() => session.IsExited);
        Assert.Equal("Ended with exit code 3", session.StateText);

        await agents.NewSessionCommand.ExecuteAsync(null);
        Assert.Equal(["Fake agent", "Fake agent 2"], agents.Sessions.Select(tab => tab.Title));
        await agents.CloseCommand.ExecuteAsync(session);
        Assert.True(second.Disposed);
        Assert.Equal("Fake agent 2", Assert.Single(agents.Sessions).Title);
    }

    [Fact]
    public async Task AnAgentThatIsNotInstalledSaysHowToGetItInsteadOfStarting()
    {
        var (context, starter, agents) = await StartAsync();
        await using var _ = context;
        var codex = agents.Agents.Single(item => item.Id == AgentCatalog.Codex);
        codex.Command = Path.Combine(context.Root, "missing", "codex.exe");
        agents.DefaultAgent = codex;

        await agents.NewSessionCommand.ExecuteAsync(null);

        Assert.Empty(starter.Started);
        Assert.Empty(agents.Sessions);
        Assert.Contains("npm install -g @openai/codex", agents.Status);
        agents.CopyInstallCommandCommand.Execute(codex);
        Assert.Equal("npm install -g @openai/codex", context.Desktop.Copied.Last());
    }

    [Fact]
    public Task ASessionStartedRightAfterItsAgentsProgramChangedRunsTheNewProgram()
    {
        var starter = new FakeAgentStarter();
        return ShellTestContext.OnUiThreadAsync(async context =>
        {
            var agents = context.Shell.CodingAgents;
            await agents.InitializeAsync();
            var item = await AddFakeAgentAsync(context, agents);
            var replacement = await context.CreateFileAsync(Path.Combine("bin", "replacement.exe"), "");

            // No wait in between: what the search for the new program finds waits for this thread, so the session starts first.
            item.Command = replacement;
            await agents.NewSessionCommand.ExecuteAsync(null);

            Assert.Equal(replacement, Assert.Single(starter.Started).Launch.Executable);
            Assert.Equal(replacement, item.Path);
        }, services => services.AddSingleton<IAgentProcessStarter>(starter));
    }

    /// <summary>The file dialog of the Browse buttons: it answers with the program queued (none: cancelled) and notes the folder it was asked to open in.</summary>
    private sealed class ProgramPicker : IFileDialogService
    {
        public Queue<string> Programs { get; } = new();
        public List<string?> Starts { get; } = [];
        public Task<string?> OpenFileAsync(string title, string filter, string? initialDirectory = null)
        {
            Starts.Add(initialDirectory);
            return Task.FromResult(Programs.TryDequeue(out var path) ? path : null);
        }
        public Task<string?> SaveFileAsync(string title, string filter, string? suggestedFileName = null) => Task.FromResult<string?>(null);
        public Task<string?> OpenFolderAsync(string title, string? initialDirectory = null) => Task.FromResult<string?>(null);
    }

    [Fact]
    public async Task BrowseFillsInAnAgentsProgramAndOpensBesideTheProgramItHas()
    {
        var picker = new ProgramPicker();
        await using var context = new ShellTestContext(configure: services =>
        {
            services.AddSingleton<IAgentProcessStarter>(new FakeAgentStarter());
            services.AddSingleton<IFileDialogService>(picker);
        });
        var agents = context.Shell.CodingAgents;
        await agents.InitializeAsync();
        var program = await context.CreateFileAsync(Path.Combine("bin", "my-agent.exe"), "");

        // A name looked up on PATH gives the dialog no folder; the picked file's full path replaces it.
        agents.NewAgentCommand = "my-agent";
        picker.Programs.Enqueue(program);
        await agents.BrowseNewAgentProgramCommand.ExecuteAsync(null);
        Assert.Null(picker.Starts[^1]);
        Assert.Equal(program, agents.NewAgentCommand);
        agents.NewAgentName = "Mine";
        agents.AddAgentCommand.Execute(null);
        var item = agents.Agents.Last();
        Assert.Equal(program, item.Agent.Command);

        // An agent with a full path opens the dialog in its folder; Cancel keeps the program, a pick replaces it.
        await agents.BrowseAgentProgramCommand.ExecuteAsync(item);
        Assert.Equal(Path.GetDirectoryName(program), picker.Starts[^1]);
        Assert.Equal(program, item.Command);
        var other = await context.CreateFileAsync(Path.Combine("tools", "other-agent.exe"), "");
        picker.Programs.Enqueue(other);
        await agents.BrowseAgentProgramCommand.ExecuteAsync(item);
        Assert.Equal(other, item.Command);
        Assert.Equal(other, item.Agent.Command);
        // The picked file is looked for again and found.
        await WaitAsync(() => item.IsDetected && item.IsInstalled);
    }

    [Fact]
    public async Task HandingOverAFileSavesItStartsTheDefaultAgentAndTypesWithoutPressingEnter()
    {
        var (context, starter, agents) = await StartAsync();
        await using var _ = context;
        await AddFakeAgentAsync(context, agents);
        var path = await context.CreateFileAsync("Cart.cs", "class Cart\n{\n    int Count;\n}\n");
        await context.Shell.OpenDocumentAsync(path);
        var editor = context.Shell.ActiveDocument!;
        editor.State.Content = "class Cart\n{\n    int Total;\n}\n";
        Assert.True(editor.State.IsDirty);

        await context.Shell.SendToAgentCommand.ExecuteAsync(null);

        // The agent reads the file from disk, so the edit is saved first.
        Assert.False(editor.State.IsDirty);
        Assert.Contains("Total", await File.ReadAllTextAsync(path));
        var process = Assert.Single(starter.Started).Process;
        var typed = Assert.Single(process.Typed);
        // The program asked for bracketed paste, so the text arrives as one paste, and nothing after it submits it.
        Assert.StartsWith("\u001b[200~", typed);
        Assert.EndsWith("\u001b[201~", typed);
        Assert.Contains("Cart.cs", typed);
        Assert.DoesNotContain('\r', typed);
        Assert.DoesNotContain('\n', typed);
        Assert.Contains("Saved 1 file", agents.Status);

        // A second hand-over goes to the session that runs rather than starting another.
        await agents.SendPromptCommand.ExecuteAsync(AgentPrompts.Quick[0]);
        Assert.Single(starter.Started);
        Assert.Equal(2, process.Typed.Count);
        Assert.Contains("Build the solution", process.Typed[1]);
    }

    [Fact]
    public async Task ProblemsAndAFailedTestAreHandedOverAsText()
    {
        var (context, starter, agents) = await StartAsync();
        await using var _ = context;
        await AddFakeAgentAsync(context, agents);
        var problem = new WpfStudio.Contracts.WorkspaceDiagnostic("CS0103", "The name 'Totl' does not exist", "Error", Path.Combine(context.Root, "Cart.cs"), 12, 5, 0, 4, "", "");

        await context.Shell.AskAgentAboutProblemsCommand.ExecuteAsync(new object[] { problem });

        var typed = Assert.Single(Assert.Single(starter.Started).Process.Typed);
        Assert.Contains("CS0103: The name 'Totl' does not exist", typed);
        Assert.Contains("line 12", typed);

        await context.Shell.AskAgentAboutProblemsCommand.ExecuteAsync(Array.Empty<object>());
        Assert.Equal("Select one or more problems first", context.Shell.Status);
    }

    [Fact]
    public async Task ASessionWaitsForTheAgentsPromptAndTypesOnOneLineWhenThereIsNoBracketedPaste()
    {
        var (context, starter, agents) = await StartAsync();
        await using var _ = context;
        await AddFakeAgentAsync(context, agents);
        starter.AnnounceBracketedPaste = false;
        var previous = CodingAgentsViewModel.ReadyTimeout;
        CodingAgentsViewModel.ReadyTimeout = TimeSpan.FromMilliseconds(200);
        try
        {
            await agents.HandOverAsync(_ => "Fix these:\n- one\n- two");
            Assert.Equal("Fix these: - one - two", Assert.Single(Assert.Single(starter.Started).Process.Typed));
            // The wait is once per session: the next hand-over types at once, even with a timeout no test would sit out.
            CodingAgentsViewModel.ReadyTimeout = TimeSpan.FromMinutes(10);
            await agents.HandOverAsync(_ => "Again").WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal("Again", Assert.Single(starter.Started).Process.Typed[1]);
        }
        finally { CodingAgentsViewModel.ReadyTimeout = previous; }
    }

    [Fact]
    public async Task AConnectedSessionGetsTheServerWithoutTheTokenOnItsCommandLine()
    {
        var (context, starter, agents) = await StartAsync();
        await using var _ = context;
        var server = context.Services.GetRequiredService<McpServerController>();
        await server.InitializeAsync();
        await server.ApplyAsync(configuration => configuration with { Enabled = true, Port = FreePort() });
        Assert.True(server.IsRunning, server.Error);
        await WaitAsync(() => agents.IsConnected);
        Assert.StartsWith("Connected to WpfStudio's tools", agents.ConnectionText);

        var claude = agents.Agents.Single(item => item.Id == AgentCatalog.ClaudeCode);
        claude.Command = await context.CreateFileAsync(Path.Combine("bin", "claude.exe"), "");
        await WaitAsync(() => claude.IsInstalled);
        agents.DefaultAgent = claude;
        await agents.NewSessionCommand.ExecuteAsync(null);

        var launch = Assert.Single(starter.Started).Launch;
        // One file per WpfStudio process, so a second window never rewrites or deletes it.
        var file = Path.Combine(DataFolder(context), AgentConnectionFileName.For(Environment.ProcessId));
        Assert.Contains("--mcp-config", launch.Arguments);
        Assert.Contains(file, launch.Arguments);
        Assert.DoesNotContain(server.Token, launch.Arguments);
        Assert.DoesNotContain(server.Token, launch.DisplayCommand);
        // Claude Code reads the server from the file, so the programs it starts do not inherit the token either.
        Assert.Empty(launch.Environment);
        // The file the command line names is in WpfStudio's data folder, never in the folder the agent works in.
        Assert.Contains(server.Token, await File.ReadAllTextAsync(file));
        Assert.Empty(Directory.GetFiles(launch.WorkingDirectory, "agent-mcp*.json"));

        agents.ConnectToTools = false;
        await agents.NewSessionCommand.ExecuteAsync(null);
        Assert.DoesNotContain("--mcp-config", starter.Started[1].Launch.Arguments);
        Assert.Empty(starter.Started[1].Launch.Environment);

        await agents.DisposeAsync();
        Assert.False(File.Exists(file));
        Assert.All(starter.Started, started => Assert.True(started.Process.Disposed));
    }

    [Fact]
    public async Task TurnOnStartsTheToolsAsTheirSwitchDoes()
    {
        var (context, _, agents) = await StartAsync();
        await using var __ = context;
        var server = context.Services.GetRequiredService<McpServerController>();
        await server.InitializeAsync();
        await server.ApplyAsync(configuration => configuration with { Port = FreePort() });
        Assert.Equal("WpfStudio's tools are off", agents.ConnectionText);
        Assert.True(agents.CanTurnOnTools);

        await agents.TurnOnToolsCommand.ExecuteAsync(null);

        Assert.True(server.IsRunning, server.Error);
        Assert.True(server.Configuration.Enabled);
        Assert.False(agents.CanTurnOnTools);
        await server.ApplyAsync(configuration => configuration with { Enabled = false });
    }

    [Fact]
    public async Task SettingsAreKeptAndTheRetiredAssistantKeyIsDeleted()
    {
        var starter = new FakeAgentStarter();
        await using var context = new ShellTestContext(configure: services => services.AddSingleton<IAgentProcessStarter>(starter));
        var data = DataFolder(context);
        Directory.CreateDirectory(data);
        await File.WriteAllTextAsync(Path.Combine(data, AgentSettingsStore.RetiredAssistantFile), "{\"ProtectedApiKey\":\"AQAAAN\"}");
        await File.WriteAllTextAsync(Path.Combine(data, AgentConnectionFileName.Shared), "{\"left\":\"by an older version\"}");
        await File.WriteAllTextAsync(Path.Combine(data, AgentConnectionFileName.For(Environment.ProcessId)), "{\"left\":\"by a crash\"}");
        var agents = context.Shell.CodingAgents;
        await agents.InitializeAsync();
        Assert.False(File.Exists(Path.Combine(data, AgentSettingsStore.RetiredAssistantFile)));
        Assert.Empty(Directory.GetFiles(data, "agent-mcp*.json"));

        var codex = agents.Agents.Single(item => item.Id == AgentCatalog.Codex);
        codex.Arguments = "--model o4";
        agents.DefaultAgent = codex;
        agents.ConnectToTools = false;
        await AddFakeAgentAsync(context, agents, "Own agent");
        agents.DefaultAgent = codex;
        // Saving waits for the typing to stop, so the file is read until it holds the last change.
        var store = new AgentSettingsStore(data);
        var saved = await store.LoadAsync();
        for (var attempt = 0; attempt < 200 && !(saved.DefaultAgent == AgentCatalog.Codex && saved.Agents.Any(entry => entry.Name == "Own agent")); attempt++)
        {
            await Task.Delay(25);
            saved = await store.LoadAsync();
        }
        Assert.Equal(AgentCatalog.Codex, saved.DefaultAgent);
        Assert.False(saved.ConnectToTools);
        var changed = Assert.Single(saved.Agents, entry => entry.Id == AgentCatalog.Codex);
        // Only what differs from the built-in agent is kept, so a later improvement to the rest still reaches the user.
        Assert.Equal("--model o4", changed.Arguments);
        Assert.Null(changed.Command);
        Assert.Null(changed.ToolArguments);
        Assert.DoesNotContain(saved.Agents, entry => entry.Id == AgentCatalog.ClaudeCode);
        var own = Assert.Single(saved.Agents, entry => entry.Name == "Own agent");
        Assert.EndsWith("Own-agent.exe", own.Command);

        agents.ResetAgentCommand.Execute(codex);
        Assert.Equal(AgentCatalog.BuiltIn.Single(agent => agent.Id == AgentCatalog.Codex).Arguments, codex.Arguments);
        agents.RemoveAgentCommand.Execute(agents.Agents.Single(item => item.Name == "Own agent"));
        Assert.DoesNotContain(agents.Agents, item => item.Name == "Own agent");
    }

    [Fact]
    public async Task ClosingTheSolutionEndsTheSessionsStartedForIt()
    {
        var (context, starter, agents) = await StartAsync();
        await using var _ = context;
        await AddFakeAgentAsync(context, agents);
        await agents.NewSessionCommand.ExecuteAsync(null);
        var unbound = Assert.Single(agents.Sessions);

        // A session started with nothing open belongs to no solution, so a solution closing leaves it running.
        context.Shell.Messenger.Send(new WorkspaceChangedMessage(null));
        Assert.True(unbound.IsRunning);
        Assert.False(starter.Started[0].Process.Terminated);

        var solution = Directory.CreateDirectory(Path.Combine(context.Root, "Shop")).FullName;
        agents.Attach(new FolderHost(solution));
        await agents.NewSessionCommand.ExecuteAsync(null);
        var bound = agents.Sessions[1];
        Assert.Equal(solution, starter.Started[1].Launch.WorkingDirectory);

        context.Shell.Messenger.Send(new WorkspaceChangedMessage(null));
        Assert.True(starter.Started[1].Process.Terminated);
        await WaitAsync(() => bound.IsExited);
        // The tab stays with what the agent wrote, so the user can still read it.
        Assert.Equal(2, agents.Sessions.Count);
        Assert.True(unbound.IsRunning);
    }

    [Fact]
    public async Task AHandOverGoesToASessionInTheOpenSolutionsFolder()
    {
        var (context, starter, agents) = await StartAsync();
        await using var _ = context;
        await AddFakeAgentAsync(context, agents);
        var host = new FolderHost(null);
        agents.Attach(host);
        await agents.NewSessionCommand.ExecuteAsync(null);
        var home = Assert.Single(agents.Sessions);

        // A solution opened after the session started: the session keeps running in the home folder, where the solution's relative paths mean nothing.
        host.Folder = Directory.CreateDirectory(Path.Combine(context.Root, "Shop")).FullName;
        agents.SelectedSession = home;
        await agents.HandOverAsync(_ => "@src/App.cs ");

        Assert.Empty(starter.Started[0].Process.Typed);
        Assert.Equal(2, starter.Started.Count);
        Assert.Equal(host.Folder, starter.Started[1].Launch.WorkingDirectory);
        Assert.Equal("\u001b[200~@src/App.cs \u001b[201~", Assert.Single(starter.Started[1].Process.Typed));
        Assert.True(home.IsRunning);
    }

    [Fact]
    public async Task ASessionStillStartingWhenItsSolutionClosesIsEndedOnceItHasAProgram()
    {
        var (context, starter, agents) = await StartAsync();
        await using var _ = context;
        await AddFakeAgentAsync(context, agents);
        var host = new FolderHost(Directory.CreateDirectory(Path.Combine(context.Root, "Shop")).FullName);
        agents.Attach(host);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        starter.Gate = gate.Task;
        var starting = agents.NewSessionCommand.ExecuteAsync(null);
        var session = Assert.Single(agents.Sessions);
        Assert.Equal(AgentSessionState.Starting, session.State);

        host.Folder = null;
        context.Shell.Messenger.Send(new WorkspaceChangedMessage(null));
        gate.SetResult();
        await starting;

        var process = Assert.Single(starter.Started).Process;
        Assert.True(process.Disposed);
        Assert.True(session.IsExited);
        Assert.Equal("Stopped: its solution was closed", session.StateText);
        Assert.Null(session.Process);
    }

    [Fact]
    public async Task ADamagedSettingsFileIsReportedAndKeptBeforeAChangeReplacesIt()
    {
        var starter = new FakeAgentStarter();
        await using var context = new ShellTestContext(configure: services => services.AddSingleton<IAgentProcessStarter>(starter));
        var data = DataFolder(context);
        Directory.CreateDirectory(data);
        var path = Path.Combine(data, AgentSettingsStore.FileName);
        const string Damaged = "{ \"DefaultAgent\": \"codex\", \"Agents\": [ { \"Id\": \"mine\", \"Name\": \"Mine\", \"Command\": \"mine.exe\" }, ] }";
        await File.WriteAllTextAsync(path, Damaged);
        var agents = context.Shell.CodingAgents;

        await agents.InitializeAsync();

        Assert.StartsWith("agents.json could not be read", agents.Status);
        Assert.Contains("a copy of it is kept beside it first", agents.Status);
        Assert.DoesNotContain(agents.Agents, item => item.Name == "Mine");
        await Task.Delay(600);
        Assert.Equal(Damaged, await File.ReadAllTextAsync(path));

        agents.ConnectToTools = false;

        await WaitAsync(() => agents.Status.Contains("kept as agents.json.bak", StringComparison.Ordinal));
        Assert.Equal(Damaged, await File.ReadAllTextAsync(path + ".bak"));
        Assert.False((await new AgentSettingsStore(data).LoadAsync()).ConnectToTools);
    }

    [Fact]
    public async Task AChangeMadeJustBeforeClosingIsSavedAsTheListCloses()
    {
        var (context, _, agents) = await StartAsync();
        await using var _ = context;

        // Closed at once, before the delayed save would run: the change is written as the list closes.
        agents.ConnectToTools = false;
        await agents.DisposeAsync();

        Assert.False((await new AgentSettingsStore(DataFolder(context)).LoadAsync()).ConnectToTools);
    }

    [Fact]
    public async Task ClosingOrSwitchingTheSolutionOrWpfStudioAsksBeforeSessionsEnd()
    {
        var (context, starter, agents) = await StartAsync();
        await using var _ = context;
        await AddFakeAgentAsync(context, agents);
        var host = new FolderHost(null);
        agents.Attach(host);
        await agents.NewSessionCommand.ExecuteAsync(null);
        var solution = Directory.CreateDirectory(Path.Combine(context.Root, "Shop")).FullName;
        host.Folder = solution;
        await agents.NewSessionCommand.ExecuteAsync(null);

        // Opening the same solution again, or one in the same folder, ends nothing, so nothing is asked.
        Assert.True(await agents.ConfirmEndSessionsAsync(solution));
        Assert.Empty(context.Dialogs.Confirmed);
        // With no answer the dialog was cancelled: the solution stays open and its session runs.
        Assert.False(await agents.ConfirmEndSessionsAsync(null));
        context.Dialogs.Confirmations.Enqueue(true);
        Assert.True(await agents.ConfirmEndSessionsAsync(Path.Combine(context.Root, "Other")));
        // Closing WpfStudio also ends the session started with nothing open.
        Assert.False(await context.Shell.TryCloseAsync());

        Assert.Equal(
        [
            ("Close the solution", "1 agent session is running in this solution. Closing the solution ends it, and an agent in the middle of a change leaves it unfinished. Close anyway?"),
            ("Close the solution", "1 agent session is running in this solution. Closing the solution ends it, and an agent in the middle of a change leaves it unfinished. Close anyway?"),
            ("Close WpfStudio", "2 agent sessions are running. Closing WpfStudio ends them, and an agent in the middle of a change leaves it unfinished. Close anyway?"),
        ], context.Dialogs.Confirmed);
        Assert.All(agents.Sessions, session => Assert.True(session.IsRunning));
        Assert.All(starter.Started, started => Assert.False(started.Process.Terminated));
    }

    private sealed class FolderHost(string? folder) : ICodingAgentHost
    {
        public string? Folder { get; set; } = folder;
        public string? AgentWorkspaceFolder => Folder;
        public AgentFileContext? AgentFile => null;
        public Task<int> SaveForAgentAsync() => Task.FromResult(0);
        public void ShowAgents() { }
        public void OpenAgentSettings() { }
    }

    internal sealed class FakeAgentStarter : IAgentProcessStarter
    {
        public List<(AgentLaunch Launch, FakeAgentProcess Process)> Started { get; } = [];
        /// <summary>Whether the program asks for bracketed paste as soon as it starts, as Claude Code, Codex and Gemini do at their prompt.</summary>
        public bool AnnounceBracketedPaste { get; set; } = true;

        /// <summary>Holds every start until it completes, as a slow program's start does.</summary>
        public Task? Gate { get; set; }

        public async Task<IAgentProcess> StartAsync(AgentLaunch launch, Action<byte[]> observeOutput, CancellationToken cancellationToken)
        {
            if (Gate is { } gate) await gate;
            var process = new FakeAgentProcess();
            Started.Add((launch, process));
            if (AnnounceBracketedPaste) observeOutput(Encoding.ASCII.GetBytes("Welcome\u001b[?2004h> "));
            return process;
        }
    }

    internal sealed class FakeAgentProcess : IAgentProcess
    {
        private readonly TaskCompletionSource<int> _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<string> Typed { get; } = [];
        public bool Terminated { get; private set; }
        public bool Disposed { get; private set; }
        public ConPtySession? Terminal => null;
        public Task<int> Exited => _exited.Task;
        public ValueTask WriteAsync(string text, CancellationToken cancellationToken = default) { Typed.Add(text); return ValueTask.CompletedTask; }
        public void Terminate() { Terminated = true; _exited.TrySetResult(1); }
        public void Exit(int code) => _exited.TrySetResult(code);
        public ValueTask DisposeAsync() { Disposed = true; _exited.TrySetResult(-1); return ValueTask.CompletedTask; }
    }
}
