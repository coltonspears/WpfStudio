namespace WpfStudio.Core.Agents.History;

/// <summary>
/// The conversations of every agent whose files WpfStudio can read. All reading happens on the thread pool.
/// </summary>
public sealed class AgentHistory : IAgentHistory
{
    // A conversation is written down a moment before or after the time WpfStudio notes for the session's start.
    private static readonly TimeSpan StartTolerance = TimeSpan.FromSeconds(5);

    private readonly IReadOnlyList<IAgentHistoryReader> _readers;

    /// <summary>
    /// Creates the history of the agents that keep their conversations in <paramref name="folders"/>.
    /// </summary>
    public AgentHistory(AgentHistoryFolders folders)
    {
        _readers =
        [
            new ClaudeHistoryReader(folders.Claude),
            new CodexHistoryReader(folders.Codex),
            new CursorHistoryReader(folders.Cursor),
            new CopilotHistoryReader(folders.Copilot),
            new OpencodeHistoryReader(folders.Opencode)
        ];
    }

    /// <inheritdoc/>
    public async Task<AgentHistoryList> ListAsync(AgentFolderScope? scope, CancellationToken cancellationToken = default)
    {
        var lists = await Task.WhenAll(_readers.Select(reader => Task.Run(() => List(reader, scope, cancellationToken), cancellationToken))).ConfigureAwait(false);

        return new AgentHistoryList(
            [
                .. lists
                    .SelectMany(list => list.Conversations)
                    .OrderByDescending(conversation => conversation.Updated)
            ],
            [.. lists.SelectMany(list => list.Problems)]);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<AgentMessage>> ReadAsync(AgentConversation conversation, CancellationToken cancellationToken = default)
    {
        var reader = ReaderOf(conversation.AgentId) ?? throw new ArgumentException("The conversations of " + conversation.AgentId + " can't be read.", nameof(conversation));

        return Task.Run(() => Join(reader.Read(conversation, cancellationToken)), cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<AgentConversation?> FindAsync(AgentConversationClue clue, CancellationToken cancellationToken = default)
    {
        if (ReaderOf(clue.AgentId) is not { } reader)
        {
            return null;
        }

        var list = await Task.Run(() => List(reader, AgentFolderScope.Below(clue.Folder), cancellationToken), cancellationToken).ConfigureAwait(false);
        if (clue.ConversationId is not null)
        {
            return list.Conversations.FirstOrDefault(conversation => conversation.Id == clue.ConversationId);
        }

        return list.Conversations
            .Where(conversation => AgentFolderScope.IsSame(conversation.Folder, clue.Folder))
            .Where(conversation => conversation.Created >= clue.Started - StartTolerance && !clue.Taken.Contains(conversation.Id))
            .MinBy(conversation => conversation.Created);
    }

    private IAgentHistoryReader? ReaderOf(string agentId) => _readers.FirstOrDefault(reader => reader.AgentId == agentId);

    private static AgentHistoryList List(IAgentHistoryReader reader, AgentFolderScope? scope, CancellationToken cancellationToken = default)
    {
        try
        {
            return new AgentHistoryList([.. reader.List(scope, cancellationToken).Select(OnlyWhereItsFolderIs)], []);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            var agent = AgentCatalog.BuiltIn.First(known => known.Id == reader.AgentId);

            return new AgentHistoryList([], [$"The conversations of {agent.Name} could not be read: {error.Message}"]);
        }
    }

    // An agent finds a conversation only from the folder it was held in, and worktrees are deleted once their work is merged.
    private static AgentConversation OnlyWhereItsFolderIs(AgentConversation conversation) =>
        conversation.CanResume && !Directory.Exists(conversation.Folder) ? conversation with { CanResume = false } : conversation;

    // An agent writes one answer in pieces, with its tool calls between them.
    private static IReadOnlyList<AgentMessage> Join(IEnumerable<AgentMessage> messages)
    {
        var joined = new List<AgentMessage>();
        foreach (var message in messages)
        {
            if (joined.LastOrDefault() is { } last && last.Speaker == message.Speaker)
            {
                joined.RemoveAt(joined.Count - 1);
                joined.Add(last with { Text = last.Text + "\n\n" + message.Text });
            }
            else
            {
                joined.Add(message);
            }
        }

        return joined;
    }
}
