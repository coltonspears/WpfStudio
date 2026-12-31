using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Agents.Conversations.Messages;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Agents;
using WpfStudio.Core.Agents.History;

namespace WpfStudio.App.Features.Agents.Conversations;

/// <summary>
/// The history in the Agents pane: earlier conversations with every agent on this computer, wherever they were held.
/// </summary>
public sealed partial class ConversationsViewModel : ObservableRecipient, IRecipient<ShareConversationMessage>, IRecipient<WorkspaceChangedMessage>
{
    private const int RecentCount = 5;

    private readonly IAgentHistory _history;
    private readonly IConversationSharing _sharing;
    private IReadOnlyList<AgentConversation> _listed = [];
    private IReadOnlyList<ConversationViewModel> _all = [];
    private IReadOnlyList<AgentItemViewModel> _agents = [];
    private IReadOnlyList<CodingAgent> _installed = [];
    private ICodingAgentHost? _host;
    private string? _listedFolder;
    private bool _isListed;

    /// <summary>
    /// Creates the history. Nothing is read before the first <see cref="RefreshCommand"/>.
    /// </summary>
    public ConversationsViewModel(IAgentHistory history, IConversationSharing sharing, IMessenger messenger)
        : base(messenger)
    {
        _history = history;
        _sharing = sharing;
        IsActive = true;
    }

    /// <summary>
    /// The conversations that match the search, newest first.
    /// </summary>
    public ObservableCollection<ConversationViewModel> Conversations { get; } = [];

    /// <summary>
    /// The newest few, for the pane while no session is open.
    /// </summary>
    public ObservableCollection<ConversationViewModel> Recent { get; } = [];

    /// <summary>
    /// Words that a listed conversation has in its title, agent, branch or folder.
    /// </summary>
    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    /// <summary>
    /// Whether conversations of every folder are listed, rather than those of the open solution's repository.
    /// </summary>
    [ObservableProperty]
    public partial bool IsEverywhere { get; set; }

    /// <summary>
    /// Whether a solution is open, without which there is only everywhere.
    /// </summary>
    [ObservableProperty]
    public partial bool HasSolution { get; private set; }

    /// <summary>
    /// Whether there is a recent conversation.
    /// </summary>
    [ObservableProperty]
    public partial bool HasRecent { get; private set; }

    /// <summary>
    /// Why the list is empty; empty when it isn't.
    /// </summary>
    [ObservableProperty]
    public partial string EmptyText { get; private set; } = "";

    /// <summary>
    /// What came of the last action, or which agent's conversations could not be read.
    /// </summary>
    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [RelayCommand]
    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        try
        {
            var folder = _host?.AgentWorkspaceFolder;
            HasSolution = folder is not null;
            _listedFolder = folder;
            _isListed = true;

            var scope = folder is null || IsEverywhere ? null : AgentFolderScope.Around(folder);
            var list = await _history.ListAsync(scope, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            _listed = list.Conversations;
            Status = string.Join(Environment.NewLine, list.Problems);
            ShowListed(Installed());
        }
        catch (OperationCanceledException)
        {
            // A newer refresh has taken over.
        }
        catch (Exception error)
        {
            Status = "The conversations could not be read: " + error.Message;
        }
    }

    /// <summary>
    /// Resumes a conversation, or opens it to read where it can't be resumed.
    /// </summary>
    [RelayCommand]
    private static void Open(ConversationViewModel? conversation)
    {
        var command = conversation?.CanResume == true ? conversation.ResumeCommand : conversation?.ReadCommand;
        if (command?.CanExecute(null) == true)
        {
            command.Execute(null);
        }
    }

    [RelayCommand]
    private async Task ContinueFileAsync()
    {
        try
        {
            if (await _sharing.ChooseFileAsync() is { } path)
            {
                Messenger.Send(new ContinueFileMessage(path));
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Status = "The file could not be opened: " + error.Message;
        }
    }

    /// <summary>
    /// Connects the history to the shell and to the pane's list of agents.
    /// </summary>
    public void Attach(ICodingAgentHost host, IReadOnlyList<AgentItemViewModel> agents)
    {
        _host = host;
        _agents = agents;
        UpdateAgents();
    }

    /// <summary>
    /// Offers what can be done with the agents that are installed now. Their programs can be found after the conversations.
    /// </summary>
    public void UpdateAgents()
    {
        var installed = Installed();
        if (_listed.Count > 0 && !installed.Select(agent => agent.Id).SequenceEqual(_installed.Select(agent => agent.Id)))
        {
            ShowListed(installed);
        }
    }

    /// <inheritdoc/>
    public void Receive(ShareConversationMessage message) => ShareAsync(message.Conversation, message.Share).Forget();

    /// <inheritdoc/>
    public void Receive(WorkspaceChangedMessage message)
    {
        // The message also comes when the open solution's projects have changed.
        if (_isListed && _listedFolder != _host?.AgentWorkspaceFolder)
        {
            RefreshCommand.ExecuteAsync(null).Forget();
        }
    }

    partial void OnSearchTextChanged(string value) => ShowMatches();

    partial void OnIsEverywhereChanged(bool value) => RefreshCommand.ExecuteAsync(null).Forget();

    private async Task ShareAsync(AgentConversation conversation, ConversationShare share)
    {
        try
        {
            Status = share switch
            {
                ConversationShare.Editor    => await OpenAsync(conversation),
                ConversationShare.Clipboard => await _sharing.TryCopyAsync(conversation) ? "Copied as Markdown." : "Another application is using the clipboard. Try again.",
                _                           => await _sharing.SaveAsync(conversation) is { } path ? "Saved as " + path + "." : ""
            };
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Status = "The conversation could not be read: " + error.Message;
        }
    }

    private async Task<string> OpenAsync(AgentConversation conversation)
    {
        var path = await _sharing.WriteAsync(conversation);
        if (_host is not null)
        {
            await _host.OpenFileAsync(path);
        }

        return "";
    }

    private IReadOnlyList<CodingAgent> Installed() =>
    [
        .. _agents
            .Where(item => item.IsInstalled)
            .Select(item => item.Agent)
    ];

    private void ShowListed(IReadOnlyList<CodingAgent> installed)
    {
        _installed = installed;
        _all = [.. _listed.Select(conversation => new ConversationViewModel(conversation, installed, Messenger))];
        Show(Recent, _all.Take(RecentCount));
        HasRecent = Recent.Count > 0;
        ShowMatches();
    }

    private void ShowMatches()
    {
        Show(Conversations, _all.Where(conversation => conversation.Matches(SearchText)));
        EmptyText = (Conversations.Count, _all.Count) switch
        {
            ( > 0, _)                           => "",
            (_, > 0)                            => "No conversation matches the search.",
            _ when HasSolution && !IsEverywhere => "No agent has worked in this solution's repository yet.",
            _                                   => "No conversation with Claude Code, Codex, Cursor, GitHub Copilot or opencode was found."
        };
    }

    private static void Show(ObservableCollection<ConversationViewModel> list, IEnumerable<ConversationViewModel> conversations)
    {
        list.Clear();
        foreach (var conversation in conversations)
        {
            list.Add(conversation);
        }
    }
}
