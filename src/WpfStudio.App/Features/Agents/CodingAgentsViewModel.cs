using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Agents.Conversations;
using WpfStudio.App.Features.Agents.Conversations.Messages;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Agents;
using WpfStudio.Core.Agents.History;
using WpfStudio.Core.IO;
using WpfStudio.Core.Threading;
using WpfStudio.Mcp;

namespace WpfStudio.App.Features.Agents;

/// <summary>A file an agent is handed: its path and, when lines are selected, the first and last of them (0 otherwise).</summary>
public sealed record AgentFileContext(string Path, int StartLine, int EndLine);

/// <summary>What the Agents pane needs from the shell.</summary>
public interface ICodingAgentHost
{
    /// <summary>The folder of the open solution or project; null when nothing is open.</summary>
    string? AgentWorkspaceFolder { get; }
    /// <summary>The file in the editor, or in the editor last used before a tool pane took the focus; null when no file is open.</summary>
    AgentFileContext? AgentFile { get; }
    /// <summary>
    /// Saves every open document with unsaved edits, as Build does, because an agent reads files from disk. The number of
    /// documents saved; -1 when a save failed or was cancelled.
    /// </summary>
    Task<int> SaveForAgentAsync();
    /// <summary>Brings the Agents pane forward.</summary>
    void ShowAgents();
    void OpenAgentSettings();

    /// <summary>
    /// Opens a file in an editor tab.
    /// </summary>
    Task OpenFileAsync(string path);
}

/// <summary>
/// The Agents pane and the coding agents half of Settings › Agents: runs Claude Code, Codex, Cursor and other agent
/// programs in terminal tabs, starts them already connected to WpfStudio's MCP server when it runs, and types what the
/// user is looking at into an agent's prompt without submitting it.
/// </summary>
public sealed partial class CodingAgentsViewModel : ObservableRecipient, IRecipient<WorkspaceChangedMessage>, IRecipient<ResumeConversationMessage>, IRecipient<ContinueConversationMessage>,
    IRecipient<ContinueFileMessage>, IAsyncDisposable
{
    /// <summary>How long a hand-over waits for a starting agent's prompt before typing anyway.</summary>
    internal static TimeSpan ReadyTimeout { get; set; } = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(400);
    private readonly IAgentProcessStarter _starter;
    private readonly AgentSettingsStore _store;
    private readonly McpServerController _server;
    private readonly IUserDialogService _dialogs;
    private readonly IFileDialogService _files;
    private readonly IClipboardService _clipboard;
    private readonly IDesktopService _desktop;
    private readonly IUiDispatcher _dispatcher;
    private readonly IMessenger _messenger;
    private readonly NetworkPreferences _network;
    private readonly AgentSessionTabs _tabs;
    private readonly IConversationSharing _sharing;
    private readonly string _dataDirectory;
    private readonly string _userHome;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SerialDebouncedWork _save;
    private readonly Dictionary<string, string?> _found = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _counts = new(StringComparer.OrdinalIgnoreCase);
    private ICodingAgentHost? _host;
    private Task? _initialization;
    private bool _loading, _disposed;
    // A change not written yet. Nothing is written before agents.json was read; a file that could not be read is reported in
    // Status and is replaced only by a change the user makes, after the store has kept a copy of it beside it.
    private volatile bool _unsaved;
    private int _detection;

    public CodingAgentsViewModel(IAgentProcessStarter starter, AgentSettingsStore store, McpServerController server, IUserDialogService dialogs, IFileDialogService files,
        IClipboardService clipboard, IDesktopService desktop, IUiDispatcher dispatcher, IMessenger messenger, Microsoft.Extensions.Options.IOptions<WpfStudio.Core.StudioPaths> paths,
        NetworkPreferences network, ConversationsViewModel conversations, IAgentSessionMemory memory, IConversationSharing sharing)
        : base(messenger)
    {
        Conversations = conversations;
        _tabs = new AgentSessionTabs(memory, dispatcher);
        _sharing = sharing;
        _starter = starter; _store = store; _server = server; _dialogs = dialogs; _files = files; _clipboard = clipboard; _desktop = desktop; _dispatcher = dispatcher; _messenger = messenger;
        _network = network;
        _dataDirectory = paths.Value.DataDirectory;
        _userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _save = new(_lifetime.Token);
        Load(new AgentSettings());
        server.Changed += ServerChanged;
        RefreshConnection();
        IsActive = true;
    }

    /// <summary>Connects the pane to the shell; the shell calls this once.</summary>
    public void Attach(ICodingAgentHost host)
    {
        _host = host;
        Conversations.Attach(host, Agents);
    }
    private ICodingAgentHost Host => _host ?? throw new InvalidOperationException("The shell has not attached to the Agents pane yet.");

    /// <summary>Every agent, built-in ones first, in the order of the dropdown.</summary>
    public ObservableCollection<AgentItemViewModel> Agents { get; } = [];

    /// <summary>
    /// The pane's tabs.
    /// </summary>
    public ObservableCollection<AgentSessionViewModel> Sessions => _tabs.Sessions;

    /// <summary>
    /// Earlier conversations with every agent on this computer.
    /// </summary>
    public ConversationsViewModel Conversations { get; }

    /// <summary>
    /// Whether the history takes the place of the sessions. They go on running behind it.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSessionShown))]
    [NotifyPropertyChangedFor(nameof(IsStartShown))]
    public partial bool IsHistoryShown { get; set; }

    /// <summary>
    /// Whether the sessions' tabs are shown.
    /// </summary>
    public bool IsSessionShown => HasSessions && !IsHistoryShown;

    /// <summary>
    /// Whether the page for a pane without sessions is shown.
    /// </summary>
    public bool IsStartShown => !HasSessions && !IsHistoryShown;

    /// <summary>The prompt menu of the pane's toolbar.</summary>
    public IReadOnlyList<AgentQuickPrompt> QuickPrompts => AgentPrompts.Quick;
    /// <summary>What an agent's arguments may contain, for the settings page.</summary>
    public string PlaceholderText { get; } = string.Join("  ", AgentCommandLine.Placeholders.Select(name => "{" + name + "}"));

    /// <summary>The agent New session starts, and the one a hand-over starts when no session runs. Remembered.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsCursorDefault))] public partial AgentItemViewModel? DefaultAgent { get; set; }
    partial void OnDefaultAgentChanged(AgentItemViewModel? value)
    {
        if (value is not null && value.Agent.Wiring == AgentToolWiring.UserFile) RefreshCursorInBackground();
        ScheduleSave();
    }
    /// <summary>Whether a session is told about WpfStudio's MCP server while that server runs.</summary>
    [ObservableProperty] public partial bool ConnectToTools { get; set; } = true;
    partial void OnConnectToToolsChanged(bool value) { RefreshConnection(); ScheduleSave(); }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSelectedSession))] public partial AgentSessionViewModel? SelectedSession { get; set; }
    public bool HasSelectedSession => SelectedSession is not null;
    public bool HasSessions => Sessions.Count > 0;
    /// <summary>At least one agent's program was found: the Start page's third step is done.</summary>
    [ObservableProperty] public partial bool HasInstalledAgent { get; private set; }
    [ObservableProperty] public partial string Status { get; set; } = "";
    /// <summary>Raised after a hand-over typed into a session, so the view can put the keyboard in its terminal.</summary>
    public event Action<AgentSessionViewModel>? FocusRequested;

    // ------------------------------------------------------------------ Loading and finding the programs

    /// <summary>Reads agents.json, deletes files nothing uses any more and looks for each agent's program. Safe to call more than once.</summary>
    public Task InitializeAsync() => _initialization ??= InitializeCoreAsync();

    private async Task InitializeCoreAsync()
    {
        var (settings, problem) = await _store.ReadAsync(_lifetime.Token);
        // A connection file left behind by a crash still holds a token; another window's is in use and stays.
        await Task.Run(() => { AgentConnectionFile.DeleteLeftovers(_dataDirectory); AgentSettingsStore.DeleteRetiredFiles(_dataDirectory); }, _lifetime.Token);
        if (_disposed) return;
        Load(settings);
        if (problem is not null)
            Status = $"{AgentSettingsStore.FileName} could not be read ({problem}), so WpfStudio's own agents and settings are shown. Your next change here replaces the file; a copy of it is kept beside it first.";
        RefreshCursorInBackground();
        await DetectAsync(refresh: false);
    }

    private void Load(AgentSettings settings)
    {
        _loading = true;
        try
        {
            Agents.Clear();
            foreach (var agent in AgentCatalog.Resolve(settings))
                Agents.Add(new AgentItemViewModel(agent, AgentCatalog.BuiltIn.FirstOrDefault(known => known.Id == agent.Id), ItemChanged));
            var chosen = AgentCatalog.Default([.. Agents.Select(item => item.Agent)], settings);
            DefaultAgent = Agents.First(item => item.Agent == chosen);
            ConnectToTools = settings.ConnectToTools;
        }
        finally { _loading = false; }
    }

    [RelayCommand] private Task RefreshAsync() => DetectAsync(refresh: true);

    /// <summary>Looks for each agent's program off the UI thread. Results are kept; Refresh looks again, as after installing one.</summary>
    private async Task DetectAsync(bool refresh)
    {
        if (_disposed) return;
        var detection = ++_detection;
        if (refresh) _found.Clear();
        var commands = Agents.Select(item => item.Agent.Command).Where(command => !_found.ContainsKey(command)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (commands.Length > 0)
        {
            var found = await Task.Run(() =>
            {
                var search = AgentSearchPath.Current();
                return commands.Select(command => (command, path: AgentLocator.Find(command, search))).ToArray();
            }, _lifetime.Token);
            // A newer search started while this one looked.
            if (detection != _detection || _disposed) return;
            foreach (var (command, path) in found) _found[command] = path;
        }
        foreach (var item in Agents) ApplyDetection(item);
        HasInstalledAgent = Agents.Any(item => item.IsInstalled);
        Conversations.UpdateAgents();
        if (refresh) Status = HasInstalledAgent ? "" : "No coding agent was found. Install one, then choose Refresh.";
    }

    private void ApplyDetection(AgentItemViewModel item)
    {
        if (!_found.TryGetValue(item.Agent.Command, out var path)) return;
        item.Path = path; item.IsDetected = true;
    }

    // ------------------------------------------------------------------ Settings

    private void ItemChanged(AgentItemViewModel item)
    {
        var known = item.BuiltIn;
        var command = item.Command.Trim();
        item.Agent = item.Agent with
        {
            Command = command.Length > 0 ? command : known?.Command ?? item.Agent.Command,
            Arguments = item.Arguments.Trim(),
            ToolArguments = item.ToolArguments.Trim()
        };
        if (!_found.ContainsKey(item.Agent.Command)) { item.IsDetected = false; DetectAsync(refresh: false).Forget(ReportFault); }
        else
        {
            ApplyDetection(item);
            Conversations.UpdateAgents();
        }

        ScheduleSave();
    }

    [ObservableProperty] public partial string NewAgentName { get; set; } = "";
    [ObservableProperty] public partial string NewAgentCommand { get; set; } = "";
    [ObservableProperty] public partial string NewAgentArguments { get; set; } = "";

    [RelayCommand]
    private void AddAgent()
    {
        var name = NewAgentName.Trim();
        var command = NewAgentCommand.Trim();
        if (name.Length == 0 || command.Length == 0) { Status = "Give the agent a name and the program that starts it."; return; }
        var stem = string.Concat(name.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')).Trim('-');
        var id = "custom-" + (stem.Length > 0 ? stem : "agent");
        for (var suffix = 2; Agents.Any(item => item.Id.Equals(id, StringComparison.OrdinalIgnoreCase)); suffix++) id = "custom-" + stem + "-" + suffix;
        var agent = new CodingAgent { Id = id, Name = name, Command = command, Arguments = NewAgentArguments.Trim(), IsCustom = true };
        var item = new AgentItemViewModel(agent, null, ItemChanged);
        Agents.Add(item);
        NewAgentName = NewAgentCommand = NewAgentArguments = "";
        Status = name + " was added.";
        DetectAsync(refresh: false).Forget(ReportFault);
        ScheduleSave();
    }

    private const string ProgramFilter = "Programs (*.exe;*.cmd;*.bat)|*.exe;*.cmd;*.bat|All files (*.*)|*.*";

    /// <summary>Picks an agent's program file; the full path replaces the name looked up on PATH.</summary>
    [RelayCommand]
    private async Task BrowseAgentProgramAsync(AgentItemViewModel? item)
    {
        if (item is null) return;
        if (await _files.OpenFileAsync($"Choose the program that starts {item.Name}", ProgramFilter, ProgramFolder(item.Command)) is { } path) item.Command = path;
    }

    [RelayCommand]
    private async Task BrowseNewAgentProgramAsync()
    {
        if (await _files.OpenFileAsync("Choose the program that starts the agent", ProgramFilter, ProgramFolder(NewAgentCommand)) is { } path) NewAgentCommand = path;
    }

    /// <summary>The folder of a program given by its full path, where the file dialog opens; null for a name looked up on PATH.</summary>
    private static string? ProgramFolder(string command)
    {
        var text = command.Trim().Trim('"');
        return Path.IsPathFullyQualified(text) && Path.GetDirectoryName(text) is { Length: > 0 } folder && Directory.Exists(folder) ? folder : null;
    }

    [RelayCommand]
    private void RemoveAgent(AgentItemViewModel? item)
    {
        if (item is not { IsCustom: true }) return;
        if (ReferenceEquals(DefaultAgent, item)) DefaultAgent = Agents.FirstOrDefault(other => !ReferenceEquals(other, item));
        Agents.Remove(item);
        ScheduleSave();
    }

    [RelayCommand] private void ResetAgent(AgentItemViewModel? item) => item?.Reset();

    [RelayCommand]
    private void CopyInstallCommand(AgentItemViewModel? item)
    {
        if (item is not { HasInstallCommand: true }) return;
        Status = _clipboard.TrySetText(item.InstallCommand) ? "Copied. Run it in a terminal, then choose Refresh." : "Another application is using the clipboard. Try again.";
    }

    [RelayCommand]
    private void OpenInstallPage(AgentItemViewModel? item)
    {
        if (item is { HasInstallUrl: true }) _desktop.OpenUrl(item.InstallUrl);
    }

    [RelayCommand] private void OpenSettings() => Host.OpenAgentSettings();

    private void ScheduleSave()
    {
        if (_loading || _disposed || _initialization is not { IsCompletedSuccessfully: true }) return;
        _unsaved = true;
        var settings = Snapshot();
        _save.RunAsync(SaveDelay, async token =>
            {
                var copy = _store.Copy;
                await _store.SaveAsync(settings, token);
                _unsaved = false;
                if (_store.Copy is { } kept && kept != copy) _dispatcher.Post(() => Status = $"The {AgentSettingsStore.FileName} that could not be read was kept as {Path.GetFileName(kept)} before your change was saved.");
            })
            .Forget(ex => ReportFault(new IOException("Agent settings could not be saved: " + ex.Message, ex)));
    }

    /// <summary>What agents.json holds right now.</summary>
    internal AgentSettings Snapshot() => new()
    {
        DefaultAgent = DefaultAgent?.Id ?? AgentCatalog.ClaudeCode,
        ConnectToTools = ConnectToTools,
        Agents = [.. Agents.Select(item => item.ToEntry()).OfType<AgentEntry>()]
    };

    // ------------------------------------------------------------------ WpfStudio's tools

    [ObservableProperty] public partial string ConnectionText { get; private set; } = "";
    /// <summary>The tools are off and Turn on would start them.</summary>
    [ObservableProperty] public partial bool CanTurnOnTools { get; private set; }
    [ObservableProperty] public partial bool IsConnected { get; private set; }

    private void ServerChanged() => _dispatcher.Post(() =>
    {
        if (_disposed) return;
        RefreshConnection();
        RefreshCursorInBackground();
        UpdateConnectionFileAsync().Forget(ReportFault);
    });

    private void RefreshConnection()
    {
        var running = _server.IsRunning;
        IsConnected = ConnectToTools && running;
        CanTurnOnTools = ConnectToTools && !running && _server.Error is null;
        ConnectionText = !ConnectToTools ? "New sessions are not connected to WpfStudio's tools"
            : running ? $"Connected to WpfStudio's tools ({_server.ToolNames.Count} tools)"
            : _server.Error is { } error ? "WpfStudio's tools could not start: " + error
            : "WpfStudio's tools are off";
    }

    /// <summary>Starts the MCP server, as its switch on Settings › Agents does. Choosing this button is the user's consent.</summary>
    [RelayCommand]
    private async Task TurnOnToolsAsync()
    {
        try { await _server.ApplyAsync(configuration => configuration with { Enabled = true }, _lifetime.Token); }
        catch (ArgumentException ex) { Status = ex.Message; }
        RefreshConnection();
        if (_server.IsRunning) Status = "WpfStudio's tools are on. Sessions started from now on can use them.";
    }

    /// <summary>A running session read the connection file when it started; one written later keeps the token and port current for the next.</summary>
    private async Task UpdateConnectionFileAsync()
    {
        var path = AgentConnectionFile.PathIn(_dataDirectory);
        if (_server.IsRunning && ConnectToTools)
        {
            if (File.Exists(path)) await AgentConnectionFile.WriteAsync(path, _server.Endpoint, _server.Token, _lifetime.Token);
        }
        else await Task.Run(() => AgentConnectionFile.Delete(path));
    }

    // ------------------------------------------------------------------ Cursor's own configuration

    public string CursorFile => McpClientFile.CursorPath(_userHome);
    public bool IsCursorDefault => DefaultAgent?.Agent.Wiring == AgentToolWiring.UserFile;
    [ObservableProperty] public partial string CursorText { get; private set; } = "";
    [ObservableProperty] public partial bool CanAddToCursor { get; private set; }
    [ObservableProperty] public partial bool CanRemoveFromCursor { get; private set; }
    [ObservableProperty] public partial string AddToCursorLabel { get; private set; } = "Add WpfStudio to Cursor's configuration";
    private int _cursorReads;

    private void RefreshCursorInBackground() => RefreshCursorAsync().Forget(ReportFault);

    [RelayCommand]
    private async Task RefreshCursorAsync()
    {
        var read = ++_cursorReads;
        var path = CursorFile;
        var text = await Task.Run(() => ReadOrNull(path), _lifetime.Token);
        if (read != _cursorReads || _disposed) return;
        var running = _server.IsRunning;
        var state = McpClientFile.State(text, _server.Endpoint, _server.Token);
        CanRemoveFromCursor = state is McpClientFileState.Current or McpClientFileState.Outdated;
        CanAddToCursor = running && state is McpClientFileState.Missing or McpClientFileState.Outdated;
        AddToCursorLabel = state == McpClientFileState.Outdated ? "Update WpfStudio in Cursor's configuration" : "Add WpfStudio to Cursor's configuration";
        CursorText = state switch
        {
            McpClientFileState.Unreadable => "Cursor's configuration is not JSON WpfStudio can read safely, so WpfStudio leaves it alone. Edit it in Cursor.",
            McpClientFileState.Current => "Cursor's configuration names WpfStudio's tools. Cursor sessions started from now on can use them.",
            McpClientFileState.Outdated => running ? "Cursor's configuration has an old address or token for WpfStudio." : "Cursor's configuration names WpfStudio. Turn on WpfStudio's tools for it to connect.",
            _ => running ? "Cursor reads its tools from its own configuration, which does not name WpfStudio yet." : "Turn on WpfStudio's tools, then add them to Cursor's configuration."
        };
    }

    /// <summary>Merges WpfStudio's entry into Cursor's mcp.json in the user's profile, after a confirmation that names the file. Never the one in a project, which would put the token in the repository.</summary>
    [RelayCommand]
    private async Task AddToCursorAsync()
    {
        if (!_server.IsRunning) { Status = "Turn on WpfStudio's tools first: Cursor's configuration needs their address and token."; return; }
        var path = CursorFile;
        if (!await _dialogs.ConfirmAsync("Add WpfStudio to Cursor", $"WpfStudio will add a \"{McpClientSetup.ServerName}\" entry with its address and token to\n\n{path}\n\nand keep everything else in that file. The token is then stored there as plain text for Cursor to read. Continue?")) return;
        var existing = await Task.Run(() => ReadOrNull(path), _lifetime.Token);
        if (!McpClientFile.TryAdd(existing, _server.Endpoint, _server.Token, out var updated))
        {
            Status = "Cursor's configuration is not JSON WpfStudio can read safely, so it was left as it is.";
            await RefreshCursorAsync();
            return;
        }
        await _server.PersistTokenAsync(_lifetime.Token);
        await AtomicFile.WriteAsync(path, System.Text.Encoding.UTF8.GetBytes(updated), _lifetime.Token);
        Status = "Added WpfStudio to " + path + ". Restart Cursor sessions that were already running.";
        await RefreshCursorAsync();
    }

    [RelayCommand]
    private async Task RemoveFromCursorAsync()
    {
        var path = CursorFile;
        if (!await _dialogs.ConfirmAsync("Remove WpfStudio from Cursor", $"WpfStudio will remove its \"{McpClientSetup.ServerName}\" entry from\n\n{path}\n\nand keep everything else in that file. Continue?")) return;
        var existing = await Task.Run(() => ReadOrNull(path), _lifetime.Token);
        if (!McpClientFile.TryRemove(existing, out var updated)) Status = "Cursor's configuration is not JSON WpfStudio can read safely, so it was left as it is.";
        else if (updated is null) Status = "Cursor's configuration did not name WpfStudio.";
        else
        {
            await AtomicFile.WriteAsync(path, System.Text.Encoding.UTF8.GetBytes(updated), _lifetime.Token);
            Status = "Removed WpfStudio from " + path + ".";
        }
        await RefreshCursorAsync();
    }

    private static string? ReadOrNull(string path)
    {
        try { return File.Exists(path) ? SharedFile.ReadAllText(path) : null; }
        // A file that exists but cannot be read must not look like a missing one, which Add would replace.
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return "\0unreadable"; }
    }

    // ------------------------------------------------------------------ Sessions

    [RelayCommand] private Task NewSessionAsync() => DefaultAgent is { } item ? StartAsync(item, replacing: null) : Task.CompletedTask;

    /// <summary>Starts <paramref name="item"/> in a new tab, or in <paramref name="replacing"/>'s tab. Null when it could not start.</summary>
    internal Task<AgentSessionViewModel?> StartAsync(AgentItemViewModel item, AgentSessionViewModel? replacing) => StartAsync(item, replacing, resumed: null);

    private async Task<AgentSessionViewModel?> StartAsync(AgentItemViewModel item, AgentSessionViewModel? replacing, AgentConversation? resumed)
    {
        if (_disposed) return null;
        await InitializeAsync();
        // Not found before may mean installed since: look once more before saying it is missing. After a change to the agent's
        // command the path is still the previous program's until the search for the new one has finished.
        var command = item.Agent.Command;
        var known = item.IsDetected ? item.Path : null;
        var program = known ?? await Task.Run(() => AgentLocator.Find(command, AgentSearchPath.Current()), _lifetime.Token);
        if (program is not null && known is null && item.Agent.Command == command)
        {
            _found[command] = program; ApplyDetection(item); HasInstalledAgent = true;
            Conversations.UpdateAgents();
        }
        if (program is null)
        {
            Status = item.Name + " is not installed" + (item.HasInstallCommand ? ". Install it with " + item.InstallCommand + ", then choose Refresh." : ". Get it from " + item.InstallUrl + ", then choose Refresh.");
            return null;
        }
        var agent = item.Agent;
        var workspace = _host?.AgentWorkspaceFolder;
        // An agent finds a conversation again only in the folder it was held in.
        var folder = resumed?.Folder ?? (workspace is not null && Directory.Exists(workspace) ? workspace : _userHome);
        var newId = resumed is null ? Guid.NewGuid().ToString() : null;
        var beginning = newId is null ? null : agent.Beginning(newId);
        var connection = ConnectToTools && _server.IsRunning ? new AgentConnection(_server.Endpoint.ToString(), _server.Token, AgentConnectionFile.PathIn(_dataDirectory)) : null;

        var session = replacing;
        if (session is null || !Sessions.Contains(session))
        {
            session = new AgentSessionViewModel(agent, Title(agent), folder, workspace);
            Sessions.Add(session);
            SessionsChanged();
        }
        else if (session.Detach() is { } previous) await previous.DisposeAsync();
        session.Hold(resumed, beginning is null ? null : newId);
        var generation = session.Begin(agent, folder, workspace);
        SelectedSession = session;
        IsHistoryShown = false;
        AgentLaunch launch;
        IAgentProcess process;
        try
        {
            // The proxy in Settings › Network as it is now, so a change there applies to the next session. Asked once the tab
            // shows the session starting, and off the UI thread: in System mode Windows is asked, which can take a moment while
            // an automatic configuration script loads.
            var proxy = await Task.Run(() => _network.ProxyVariables(), _lifetime.Token);
            var launched = resumed is null ? beginning ?? agent : agent.Resuming(resumed.Id);
            launch = AgentCommandLine.Create(launched, program, folder, connection, CommandProcessor, _userHome, proxy);
            if (launch.NeedsConfigFile && connection is not null) await AgentConnectionFile.WriteAsync(connection.ConfigFile, _server.Endpoint, _server.Token, _lifetime.Token);
            var paste = session.Paste;
            process = await _starter.StartAsync(launch, bytes => paste.Observe(bytes), _lifetime.Token);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (session.Generation == generation) session.Ended("Could not start: " + ex.Message);
            Status = agent.Name + " could not start: " + ex.Message;
            return null;
        }
        if (_disposed || session.Generation != generation || !Sessions.Contains(session)) { await process.DisposeAsync(); return null; }
        // The solution it was started for closed while it started: it must not go on working in that folder.
        if (session.StopRequested || !SameFolder(workspace, _host?.AgentWorkspaceFolder))
        {
            await process.DisposeAsync();
            session.Ended("Stopped: its solution was closed");
            return null;
        }
        session.Started(process, launch.DisplayCommand);
        Status = connection is null ? (ConnectToTools ? agent.Name + " started without WpfStudio's tools, which are off." : "")
            : agent.Wiring == AgentToolWiring.UserFile && !CanRemoveFromCursor ? agent.Name + " reads WpfStudio's tools from its own configuration: choose Add WpfStudio to Cursor's configuration."
            : "";
        WatchAsync(session, process, generation).Forget(ReportFault);
        if (agent.CanResume)
        {
            RememberSessions(session);
            _tabs.FollowAsync(session, process, _lifetime.Token).Forget(ReportFault);
        }

        return session;
    }

    private void RememberSessions(AgentSessionViewModel session)
    {
        // The tabs are gone from the pane once it is disposed, and still to be remembered.
        if (!_disposed)
        {
            _tabs.RememberAsync(session.WorkspaceFolder).Forget(ReportFault);
        }
    }

    private void SessionsChanged()
    {
        OnPropertyChanged(nameof(HasSessions));
        OnPropertyChanged(nameof(IsSessionShown));
        OnPropertyChanged(nameof(IsStartShown));
    }

    /// <summary>
    /// Brings the history forward.
    /// </summary>
    [RelayCommand]
    private void ShowHistory()
    {
        Host.ShowAgents();
        IsHistoryShown = true;
    }

    /// <summary>
    /// Takes up the conversation of a tab whose agent isn't running.
    /// </summary>
    [RelayCommand]
    private Task ResumeSessionAsync(AgentSessionViewModel? session) =>
        (session ?? SelectedSession) is { CanResume: true, Conversation: { } conversation } tab ? ResumeAsync(conversation, tab) : Task.CompletedTask;

    /// <summary>
    /// Opens a tab's conversation as Markdown in an editor.
    /// </summary>
    [RelayCommand]
    private async Task ReadSessionAsync(AgentSessionViewModel? session)
    {
        try
        {
            if ((session ?? SelectedSession) is { CanRead: true, Conversation: { } conversation })
            {
                await Host.OpenFileAsync(await _sharing.WriteAsync(conversation, _lifetime.Token));
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Status = "The conversation could not be read: " + error.Message;
        }
    }

    /// <summary>
    /// Asks for a tab's title.
    /// </summary>
    [RelayCommand]
    private async Task RenameSessionAsync(AgentSessionViewModel? session)
    {
        session ??= SelectedSession;
        if (session is null || await _dialogs.PromptAsync("Rename session", "Name of this tab:", session.Title) is not { } name || name.Trim().Length == 0)
        {
            return;
        }

        session.Rename(name.Trim());
        RememberSessions(session);
    }

    /// <inheritdoc/>
    public void Receive(WorkspaceChangedMessage message) => WorkspaceChanged(message.Workspace?.Path);

    /// <inheritdoc/>
    public void Receive(ResumeConversationMessage message) => ResumeAsync(message.Conversation, tab: null).Forget(ReportFault);

    /// <inheritdoc/>
    public void Receive(ContinueConversationMessage message) => ContinueAsync(message.Conversation, message.AgentId).Forget(ReportFault);

    /// <inheritdoc/>
    public void Receive(ContinueFileMessage message) => ContinueFileAsync(message.Path).Forget(ReportFault);

    private async Task ResumeAsync(AgentConversation conversation, AgentSessionViewModel? tab)
    {
        // Two programs that write to one conversation would each lose what the other adds.
        tab ??= Sessions.FirstOrDefault(session => session.Agent.Id == conversation.AgentId && session.ConversationId == conversation.Id);
        if (tab is { IsActive: true })
        {
            SelectedSession = tab;
            IsHistoryShown = false;

            return;
        }

        if (Agents.FirstOrDefault(item => item.Id == conversation.AgentId) is { } agent)
        {
            await StartAsync(agent, tab, conversation);
        }
    }

    private async Task ContinueAsync(AgentConversation conversation, string agentId)
    {
        if (Agents.FirstOrDefault(item => item.Id == agentId) is not { } agent)
        {
            return;
        }

        var path = await _sharing.WriteForAgentAsync(conversation, _lifetime.Token);
        var name = Agents.FirstOrDefault(item => item.Id == conversation.AgentId)?.Name ?? conversation.AgentId;
        if (await StartAsync(agent, replacing: null) is { } session)
        {
            await TypeAsync(session, AgentPrompts.Continue(path, name, conversation.Title), saved: 0);
        }
    }

    private async Task ContinueFileAsync(string path)
    {
        if (DefaultAgent is { } agent && await StartAsync(agent, replacing: null) is { } session)
        {
            await TypeAsync(session, AgentPrompts.ContinueFile(path), saved: 0);
        }
    }

    private async Task WatchAsync(AgentSessionViewModel session, IAgentProcess process, int generation)
    {
        var code = await process.Exited;
        await _dispatcher.InvokeAsync(() =>
        {
            if (session.Generation != generation || !ReferenceEquals(session.Process, process)) return;
            session.Ended(session.StopRequested ? "Stopped" : code == 0 ? "Ended" : $"Ended with exit code {code}");
        });
    }

    private string Title(CodingAgent agent)
    {
        var count = _counts.TryGetValue(agent.Id, out var previous) ? previous + 1 : 1;
        _counts[agent.Id] = count;
        return count == 1 ? agent.Name : agent.Name + " " + count;
    }

    private static string CommandProcessor => Environment.GetEnvironmentVariable("ComSpec") is { Length: > 0 } comspec ? comspec : Path.Combine(Environment.SystemDirectory, "cmd.exe");

    [RelayCommand]
    private void Stop(AgentSessionViewModel? session)
    {
        session ??= SelectedSession;
        if (session is not { IsRunning: true, Process: { } process }) return;
        session.StopRequested = true;
        process.Terminate();
    }

    /// <summary>Starts the session's agent again in the same tab, in the folder of the solution open now.</summary>
    [RelayCommand]
    private Task RestartAsync(AgentSessionViewModel? session)
    {
        session ??= SelectedSession;
        if (session is null) return Task.CompletedTask;
        var item = Agents.FirstOrDefault(candidate => candidate.Id == session.Agent.Id);
        if (item is null) { Status = session.Agent.Name + " is no longer in the list of agents."; return Task.CompletedTask; }
        return StartAsync(item, session);
    }

    /// <summary>Closes the tab and ends its program with everything it started.</summary>
    [RelayCommand]
    private async Task CloseAsync(AgentSessionViewModel? session)
    {
        session ??= SelectedSession;
        if (session is null || !Sessions.Contains(session)) return;
        var index = Sessions.IndexOf(session);
        Sessions.Remove(session);
        if (ReferenceEquals(SelectedSession, session) || SelectedSession is null) SelectedSession = Sessions.Count == 0 ? null : Sessions[Math.Min(index, Sessions.Count - 1)];
        SessionsChanged();
        RememberSessions(session);
        if (session.Detach() is { } process) await process.DisposeAsync();
    }

    /// <summary>Sessions started for a solution end when that solution is no longer the open one. Their output stays until their tab is closed.</summary>
    private void WorkspaceChanged(string? workspacePath)
    {
        if (_disposed) return;
        string? folder = null;
        try { folder = workspacePath is null ? null : Path.GetDirectoryName(Path.GetFullPath(workspacePath)); }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException) { }
        // A session still starting is marked too; StartAsync ends its program as soon as it has one.
        foreach (var session in Sessions.Where(session => session.IsActive && session.WorkspaceFolder is not null && !SameFolder(session.WorkspaceFolder, folder)))
        {
            session.StopRequested = true;
            session.Process?.Terminate();
        }

        // The message also comes when the open solution's projects have changed.
        if (!SameFolder(folder, _tabs.WorkspaceFolder))
        {
            ShowTabsOfAsync(folder).Forget(ReportFault);
        }
    }

    private async Task ShowTabsOfAsync(string? folder)
    {
        _tabs.Switch(folder);
        SelectATab();
        if (folder is null)
        {
            return;
        }

        await InitializeAsync();
        var remembered = await _tabs.LoadAsync(folder, _lifetime.Token);
        await _dispatcher.InvokeAsync(() => ShowRemembered(remembered, folder));
    }

    private void ShowRemembered(IReadOnlyList<RememberedSession> remembered, string folder)
    {
        // Another solution may have been opened while the conversations were looked for.
        if (_disposed || !SameFolder(folder, _tabs.WorkspaceFolder))
        {
            return;
        }

        _tabs.Restore(remembered, [.. Agents.Select(item => item.Agent)]);
        SelectATab();

        // With a session that was started meanwhile, and without those whose conversations are gone.
        _tabs.RememberAsync(folder).Forget(ReportFault);
    }

    private void SelectATab()
    {
        if (_disposed)
        {
            return;
        }

        if (SelectedSession is null || !Sessions.Contains(SelectedSession))
        {
            SelectedSession = Sessions.FirstOrDefault();
        }

        SessionsChanged();
    }

    /// <summary>
    /// Asks before closing a solution, or WpfStudio when <paramref name="exiting"/>, would end agent sessions, as the
    /// shell asks about unsaved documents. <paramref name="nextFolder"/> is the folder of the solution about to open;
    /// sessions that work there, and those started with nothing open, go on. True when nothing would end or the user agreed.
    /// </summary>
    public async Task<bool> ConfirmEndSessionsAsync(string? nextFolder, bool exiting = false)
    {
        var ending = Sessions
            .Where(session => session.IsActive && (exiting || session.WorkspaceFolder is not null && !SameFolder(session.WorkspaceFolder, nextFolder)))
            .ToList();

        return ending.Count == 0 || await _dialogs.AskAsync(EndSessionsQuestion.For(ending, exiting ? "WpfStudio" : "the solution"));
    }

    private static bool SameFolder(string? first, string? second) =>
        string.Equals(first is null ? null : Path.TrimEndingDirectorySeparator(first), second is null ? null : Path.TrimEndingDirectorySeparator(second), StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ Handing over what the user is looking at

    /// <summary>Types a prompt from the menu into the active session; one about the current file names it in the agent's notation.</summary>
    [RelayCommand]
    private Task SendPromptAsync(AgentQuickPrompt? prompt)
    {
        if (prompt is null) return Task.CompletedTask;
        AgentFileContext? file = null;
        if (prompt.NeedsFile && (file = _host?.AgentFile) is null) { Status = "Open a file first: this prompt is about the current file."; return Task.CompletedTask; }
        return HandOverAsync(agent => AgentPrompts.Fill(prompt, file is null ? "" : FileReference(agent, file, withLines: false)));
    }

    /// <summary>A reference to the file in the editor, with the selected lines when there are some.</summary>
    public Task SendFileAsync(AgentFileContext file) => HandOverAsync(agent => FileReference(agent, file, withLines: true) + " ");

    private string FileReference(CodingAgent agent, AgentFileContext file, bool withLines) =>
        AgentPrompts.FileReference(agent.Files, _host?.AgentWorkspaceFolder, file.Path, withLines ? file.StartLine : 0, withLines ? file.EndLine : 0);

    /// <summary>
    /// Saves open documents, then types the text <paramref name="prompt"/> makes for the receiving agent into the running
    /// session, starting the default agent first when none runs. Nothing is submitted: the user reads it and presses Enter.
    /// </summary>
    public async Task HandOverAsync(Func<CodingAgent, string> prompt)
    {
        if (_disposed) return;
        var saved = await Host.SaveForAgentAsync();
        if (saved < 0) { Status = "Nothing was sent: the open documents could not all be saved, and an agent reads files from disk."; Host.ShowAgents(); return; }
        Host.ShowAgents();
        // Paths in the text are relative to the open solution, so only a session that works in that folder may receive it.
        var workspace = _host?.AgentWorkspaceFolder;
        bool ForHere(AgentSessionViewModel candidate) =>
            candidate.IsRunning && SameFolder(candidate.WorkspaceFolder, workspace) && (workspace is null || SameFolder(candidate.WorkingDirectory, workspace));
        var session = SelectedSession is { } selected && ForHere(selected) ? selected : Sessions.LastOrDefault(ForHere);
        if (session is null)
        {
            if (DefaultAgent is not { } item) return;
            session = await StartAsync(item, replacing: null);
            if (session is null) return;
        }
        await TypeAsync(session, prompt(session.Agent), saved);
    }

    // Types without pressing Enter: the user reads it first.
    private async Task TypeAsync(AgentSessionViewModel session, string prompt, int saved)
    {
        SelectedSession = session;
        IsHistoryShown = false;
        await Task.WhenAny(session.Ready, Task.Delay(ReadyTimeout, _lifetime.Token));
        session.AssumeReady();
        if (_disposed || session.Process is not { } process || !session.IsRunning) { Status = session.Agent.Name + " ended before it could be given the text."; return; }
        var text = TerminalPaste.Encode(prompt, session.Paste.Enabled);
        if (text.Length == 0) return;
        try { await process.WriteAsync(text, _lifetime.Token); }
        catch (Exception ex) when (ex is System.Threading.Channels.ChannelClosedException or OperationCanceledException or IOException or ObjectDisposedException)
        { Status = session.Agent.Name + " could not be given the text: " + ex.Message; return; }
        Status = (saved > 0 ? $"Saved {saved} file{(saved == 1 ? "" : "s")} so that the agent reads what you see. " : "") + "Add to the prompt if you like, then press Enter.";
        FocusRequested?.Invoke(session);
    }

    private void ReportFault(Exception exception) => _dispatcher.Post(() => { if (!_disposed) Status = exception.Message; });

    // ------------------------------------------------------------------ Shutting down

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _server.Changed -= ServerChanged;
        _messenger.UnregisterAll(this);
        // Settings changed in the last moment before exit are written now rather than lost with the pending save. Only then is
        // the list read: there is a change only once loading has ended, and none can start now, while a load still running
        // (on a pool thread where there is no UI thread, as in tests) may be filling the list.
        var settings = _unsaved ? Snapshot() : null;
        _save.Dispose();
        await _lifetime.CancelAsync();
        IAgentProcess[] processes = [];
        await _dispatcher.InvokeAsync(() => { processes = [.. Sessions.Select(session => session.Detach()).OfType<IAgentProcess>()]; Sessions.Clear(); SelectedSession = null; });
        foreach (var process in processes)
        {
            try { await process.DisposeAsync(); }
            catch (Exception exception) when (exception is IOException or InvalidOperationException or Win32Exception) { }
        }
        if (_unsaved && settings is not null)
        {
            try { await _store.SaveAsync(settings); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
        AgentConnectionFile.Delete(AgentConnectionFile.PathIn(_dataDirectory));
        _lifetime.Dispose();
    }
}
