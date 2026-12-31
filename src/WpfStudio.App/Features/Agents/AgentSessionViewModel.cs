using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.App.Features.Agents.Conversations;
using WpfStudio.Core.Agents;
using WpfStudio.Core.Agents.History;
using WpfStudio.Runtime.Terminal;

namespace WpfStudio.App.Features.Agents;

/// <summary>
/// What a tab of the Agents pane is doing.
/// </summary>
public enum AgentSessionState
{
    /// <summary>
    /// Its program is being started.
    /// </summary>
    Starting,

    /// <summary>
    /// Its program runs.
    /// </summary>
    Running,

    /// <summary>
    /// Its program has ended, and what it wrote is still shown.
    /// </summary>
    Exited,

    /// <summary>
    /// It was brought back with its solution, and nothing has been started.
    /// </summary>
    Restored
}

/// <summary>One tab of the Agents pane: an agent's program, running or ended with its output kept until the tab is closed.</summary>
public sealed partial class AgentSessionViewModel(CodingAgent agent, string title, string workingDirectory, string? workspaceFolder) : ObservableObject
{
    private readonly string _firstTitle = title;
    public CodingAgent Agent { get; private set; } = agent;
    [ObservableProperty] public partial string Title { get; set; } = title;

    /// <summary>
    /// Tells the tab from every other one, also after it was brought back with its solution.
    /// </summary>
    public Guid Id { get; private init; } = Guid.NewGuid();

    /// <summary>
    /// Whether the user chose the title. The agent's name for the conversation doesn't replace it then.
    /// </summary>
    public bool IsRenamed { get; private set; }

    /// <summary>
    /// The conversation's id at the agent, which can be known before there is a conversation.
    /// </summary>
    public string? ConversationId { get; private set; }

    /// <summary>
    /// When the agent was last started in this tab.
    /// </summary>
    public DateTimeOffset Began { get; private set; } = DateTimeOffset.Now;

    /// <summary>
    /// The conversation as the agent keeps it; null until the first prompt was written down.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanResume))]
    [NotifyPropertyChangedFor(nameof(CanRead))]
    [NotifyPropertyChangedFor(nameof(HasConversation))]
    public partial AgentConversation? Conversation { get; private set; }

    /// <summary>
    /// Whether the agent has written the conversation down.
    /// </summary>
    public bool HasConversation => Conversation is not null;

    /// <summary>
    /// Whether the conversation's messages can be read.
    /// </summary>
    public bool CanRead => Conversation is { CanRead: true };

    /// <summary>
    /// Whether the conversation can be taken up again: its program isn't running, and the agent can continue one.
    /// </summary>
    public bool CanResume => !IsActive && Agent.CanResume && Conversation is { CanResume: true };
    /// <summary>The folder the program runs in.</summary>
    public string WorkingDirectory { get; private set; } = workingDirectory;
    /// <summary>The solution folder the session was started for; null when nothing was open. The session ends when that solution closes.</summary>
    public string? WorkspaceFolder { get; private set; } = workspaceFolder;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Terminal))] public partial IAgentProcess? Process { get; private set; }
    /// <summary>What the tab's terminal shows; it keeps showing the output after the program ended.</summary>
    public ConPtySession? Terminal => Process?.Terminal;

    /// <summary>
    /// What the tab is doing.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning))]
    [NotifyPropertyChangedFor(nameof(IsExited))]
    [NotifyPropertyChangedFor(nameof(IsActive))]
    [NotifyPropertyChangedFor(nameof(IsRestored))]
    [NotifyPropertyChangedFor(nameof(CanResume))]
    [NotifyPropertyChangedFor(nameof(StateText))]
    public partial AgentSessionState State { get; private set; } = AgentSessionState.Starting;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(StateText))] public partial string Detail { get; private set; } = "";
    public bool IsRunning => State == AgentSessionState.Running;
    public bool IsExited => State == AgentSessionState.Exited;

    /// <summary>
    /// Whether its program runs or is about to.
    /// </summary>
    public bool IsActive => State is AgentSessionState.Starting or AgentSessionState.Running;

    /// <summary>
    /// Whether it was brought back with its solution and waits to be resumed.
    /// </summary>
    public bool IsRestored => State == AgentSessionState.Restored;
    public string StateText => State switch
    {
        AgentSessionState.Starting => "Starting",
        AgentSessionState.Running => "Running",
        AgentSessionState.Restored => "Not running",
        _ => Detail.Length > 0 ? Detail : "Ended"
    };
    /// <summary>The command line as the user would type it, without the environment it got.</summary>
    [ObservableProperty] public partial string CommandLine { get; private set; } = "";

    /// <summary>Whether the program asked for bracketed paste, which also tells that its prompt is ready for input.</summary>
    internal BracketedPasteTracker Paste { get; private set; } = new();
    private TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>Completes when the program's prompt can take input, or when the program ended.</summary>
    internal Task Ready => _ready.Task;
    /// <summary>Counts starts, so the end of an earlier program does not mark a restarted one as ended.</summary>
    internal int Generation { get; private set; }
    /// <summary>Set when the user chose Stop, so the end reads as stopped rather than as a failure.</summary>
    internal bool StopRequested { get; set; }

    /// <summary>
    /// A tab brought back with its solution. Its agent is started when the user resumes it.
    /// </summary>
    internal static AgentSessionViewModel Restore(RememberedSession session, CodingAgent agent, string workspaceFolder) =>
        new(agent, session.Tab.IsRenamed ? session.Tab.Title : session.Conversation.Title, session.Tab.Folder, workspaceFolder)
        {
            Id = session.Tab.Id,
            IsRenamed = session.Tab.IsRenamed,
            ConversationId = session.Conversation.Id,
            Conversation = session.Conversation,
            Began = session.Tab.Started,
            State = AgentSessionState.Restored
        };

    /// <summary>
    /// The tab as it is remembered with its solution; null when there would be nothing to resume.
    /// </summary>
    internal SavedAgentSession? ToSaved()
    {
        if (!Agent.CanResume || (!IsActive && Conversation is null))
        {
            return null;
        }

        return new SavedAgentSession
        {
            Id = Id,
            AgentId = Agent.Id,
            ConversationId = ConversationId,
            Title = Title,
            IsRenamed = IsRenamed,
            Folder = WorkingDirectory,
            Started = Began
        };
    }

    /// <summary>
    /// Gives the tab a title of the user's own.
    /// </summary>
    internal void Rename(string title)
    {
        Title = title;
        IsRenamed = true;
    }

    /// <summary>
    /// Notes which conversation the tab holds, and takes its title. True when that is news.
    /// </summary>
    internal bool Recognize(AgentConversation conversation)
    {
        var isNews = ConversationId != conversation.Id || Conversation?.Title != conversation.Title;
        ConversationId = conversation.Id;
        Conversation = conversation;
        if (!IsRenamed)
        {
            Title = conversation.Title;
        }

        return isNews;
    }

    /// <summary>
    /// Notes the conversation the next start holds: one that is resumed, or a new one whose id may be known already.
    /// </summary>
    internal void Hold(AgentConversation? resumed, string? newId)
    {
        Conversation = resumed;
        ConversationId = resumed?.Id ?? newId;
        if (!IsRenamed)
        {
            Title = resumed?.Title ?? _firstTitle;
        }
    }

    /// <summary>Gets the tab ready for a new start of <paramref name="agent"/>, keeping its place among the tabs.</summary>
    internal int Begin(CodingAgent agent, string workingDirectory, string? workspaceFolder)
    {
        Began = DateTimeOffset.Now;
        Agent = agent; WorkingDirectory = workingDirectory; WorkspaceFolder = workspaceFolder;
        Paste = new();
        _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var ready = _ready;
        Paste.FirstEnabled += () => ready.TrySetResult();
        StopRequested = false;
        State = AgentSessionState.Starting; Detail = "";
        return ++Generation;
    }

    internal void Started(IAgentProcess process, string commandLine) { Process = process; CommandLine = commandLine; State = AgentSessionState.Running; }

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
        State = AgentSessionState.Exited; Detail = detail;
        _ready.TrySetResult();
    }
}
