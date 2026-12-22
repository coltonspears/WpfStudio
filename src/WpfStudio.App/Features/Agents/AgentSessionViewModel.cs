using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Core.Agents;
using WpfStudio.Runtime.Terminal;

namespace WpfStudio.App.Features.Agents;

public enum AgentSessionState { Starting, Running, Exited }

/// <summary>One tab of the Agents pane: an agent's program, running or ended with its output kept until the tab is closed.</summary>
public sealed partial class AgentSessionViewModel(CodingAgent agent, string title, string workingDirectory, string? workspaceFolder) : ObservableObject
{
    public CodingAgent Agent { get; private set; } = agent;

    [ObservableProperty]
    public partial string Title { get; set; } = title;

    /// <summary>The folder the program runs in.</summary>
    public string WorkingDirectory { get; private set; } = workingDirectory;
    /// <summary>The solution folder the session was started for; null when nothing was open. The session ends when that solution closes.</summary>
    public string? WorkspaceFolder { get; private set; } = workspaceFolder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Terminal))]
    public partial IAgentProcess? Process { get; private set; }

    /// <summary>What the tab's terminal shows; it keeps showing the output after the program ended.</summary>
    public ConPtySession? Terminal => Process?.Terminal;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning), nameof(IsExited), nameof(StateText))]
    public partial AgentSessionState State { get; private set; } = AgentSessionState.Starting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    public partial string Detail { get; private set; } = "";

    public bool IsRunning => State == AgentSessionState.Running;
    public bool IsExited => State == AgentSessionState.Exited;

    public string StateText => State switch
    {
        AgentSessionState.Starting => "Starting",
        AgentSessionState.Running => "Running",
        _ => Detail.Length > 0 ? Detail : "Ended"
    };

    /// <summary>The command line as the user would type it, without the environment it got.</summary>
    [ObservableProperty]
    public partial string CommandLine { get; private set; } = "";

    /// <summary>Whether the program asked for bracketed paste, which also tells that its prompt is ready for input.</summary>
    internal BracketedPasteTracker Paste { get; private set; } = new();
    private TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>Completes when the program's prompt can take input, or when the program ended.</summary>
    internal Task Ready => _ready.Task;
    /// <summary>Counts starts, so the end of an earlier program does not mark a restarted one as ended.</summary>
    internal int Generation { get; private set; }
    /// <summary>Set when the user chose Stop, so the end reads as stopped rather than as a failure.</summary>
    internal bool StopRequested { get; set; }

    /// <summary>Gets the tab ready for a new start of <paramref name="agent"/>, keeping its place among the tabs.</summary>
    internal int Begin(CodingAgent agent, string workingDirectory, string? workspaceFolder)
    {
        Agent = agent;
        WorkingDirectory = workingDirectory;
        WorkspaceFolder = workspaceFolder;
        Paste = new();
        _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var ready = _ready;
        Paste.FirstEnabled += () => ready.TrySetResult();
        StopRequested = false;
        State = AgentSessionState.Starting;
        Detail = "";
        return ++Generation;
    }

    internal void Started(IAgentProcess process, string commandLine)
    {
        Process = process;
        CommandLine = commandLine;
        State = AgentSessionState.Running;
    }

    /// <summary>Takes the process away from the tab, for a restart or a close; the caller disposes it.</summary>
    internal IAgentProcess? Detach()
    {
        var process = Process;
        Process = null;
        return process;
    }

    /// <summary>After one wait for a program that never asks for bracketed paste, later hand-overs type at once.</summary>
    internal void AssumeReady() => _ready.TrySetResult();

    internal void Ended(string detail)
    {
        State = AgentSessionState.Exited;
        Detail = detail;
        _ready.TrySetResult();
    }
}
