using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Agents.Conversations.Messages;
using WpfStudio.App.Features.Coverage;
using WpfStudio.Core.Agents;
using WpfStudio.Core.Agents.History;

namespace WpfStudio.App.Features.Agents.Conversations;

/// <summary>
/// A row of the history: a conversation and what can be done with it.
/// </summary>
public sealed partial class ConversationViewModel
{
    private readonly AgentConversation _conversation;
    private readonly IMessenger _messenger;

    /// <summary>
    /// Creates the row. <paramref name="agents"/> are the installed agents.
    /// </summary>
    public ConversationViewModel(AgentConversation conversation, IReadOnlyList<CodingAgent> agents, IMessenger messenger)
    {
        _conversation = conversation;
        _messenger = messenger;
        AgentName = AgentCatalog.BuiltIn.FirstOrDefault(agent => agent.Id == conversation.AgentId)?.Name ?? conversation.AgentId;
        CanResume = conversation.CanResume && agents.Any(agent => agent.Id == conversation.AgentId);
        Continuations = conversation.CanRead ? [.. agents.Select(agent => new ContinuationViewModel(conversation, agent, messenger))] : [];

        string?[] details = [AgentName, CoverageViewModel.Age(conversation.Updated), conversation.Branch];
        Detail = string.Join(" · ", details.OfType<string>());
    }

    /// <summary>
    /// The conversation's title.
    /// </summary>
    public string Title => _conversation.Title;

    /// <summary>
    /// The agent it was held with.
    /// </summary>
    public string AgentName { get; }

    /// <summary>
    /// The agent, when something was last said, and the branch.
    /// </summary>
    public string Detail { get; }

    /// <summary>
    /// The folder it was held in.
    /// </summary>
    public string Folder => _conversation.Folder ?? "Folder unknown";

    /// <summary>
    /// Whether the agent can take it up again.
    /// </summary>
    public bool CanResume { get; }

    /// <summary>
    /// Whether its messages can be read.
    /// </summary>
    public bool CanRead => _conversation.CanRead;

    /// <summary>
    /// Whether another agent can go on from it.
    /// </summary>
    public bool CanContinue => Continuations.Count > 0;

    /// <summary>
    /// The agents that can go on from it.
    /// </summary>
    public IReadOnlyList<ContinuationViewModel> Continuations { get; }

    /// <summary>
    /// What a double-click does, or why the conversation can't be resumed.
    /// </summary>
    public string Hint
    {
        get
        {
            if (CanResume)
            {
                return "Resume in " + AgentName;
            }

            return _conversation switch
            {
                { AgentId: AgentCatalog.Cursor, Folder: null } => "Held in Cursor's window. Continue with starts a session that reads it first.",
                { CanResume: true }                            => AgentName + " is not installed. Another agent can go on from this conversation.",
                _                                              => AgentName + " can't resume it here, for example because its folder is gone. Continue with starts a session that reads it first."
            };
        }
    }

    [RelayCommand(CanExecute = nameof(CanResume))]
    private void Resume() => _messenger.Send(new ResumeConversationMessage(_conversation));

    [RelayCommand(CanExecute = nameof(CanRead))]
    private void Read() => Share(ConversationShare.Editor);

    [RelayCommand(CanExecute = nameof(CanRead))]
    private void Copy() => Share(ConversationShare.Clipboard);

    [RelayCommand(CanExecute = nameof(CanRead))]
    private void Save() => Share(ConversationShare.File);

    /// <summary>
    /// Whether every word of a search is in the title, the agent, the branch or the folder.
    /// </summary>
    public bool Matches(string search) => search
        .Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .All(word => Title.Contains(word, StringComparison.CurrentCultureIgnoreCase)
                     || Detail.Contains(word, StringComparison.CurrentCultureIgnoreCase)
                     || Folder.Contains(word, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>
    /// The title and details, which a screen reader reads for the row.
    /// </summary>
    public override string ToString() => $"{Title}, {Detail}";

    private void Share(ConversationShare share) => _messenger.Send(new ShareConversationMessage(_conversation, share));
}
