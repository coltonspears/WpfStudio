namespace WpfStudio.Core.Agents.History;

/// <summary>
/// The conversations of every agent whose files WpfStudio can read. All reading happens on the thread pool.
/// </summary>
public sealed class AgentHistory : IAgentHistory
{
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
        var query = new ConversationQuery(scope);
        var lists = await Task.WhenAll(_readers.Select(reader => Task.Run(() => List(reader, query, cancellationToken), cancellationToken))).ConfigureAwait(false);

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
    public async Task<AgentConversationMatch> FindAsync(AgentConversationClue clue, CancellationToken cancellationToken = default)
    {
        if (ReaderOf(clue.AgentId) is not { } reader)
        {
            return new AgentConversationMatch(null);
        }

        var query = new ConversationQuery(AgentFolderScope.Below(clue.Folder))
        {
            Id = clue.ConversationId
        };
        var list = await Task.Run(() => List(reader, query, cancellationToken), cancellationToken).ConfigureAwait(false);
        var candidates = clue.ConversationId is null ? list.Conversations.Where(conversation => CanBegin(clue, conversation)) : list.Conversations;

        return new AgentConversationMatch(candidates.MinBy(conversation => conversation.Created), list.Problems.FirstOrDefault());
    }

    private static bool CanBegin(AgentConversationClue clue, AgentConversation conversation) =>
        AgentFolderScope.IsSame(conversation.Folder, clue.Folder)
        && new AgentRun(clue.Started).CanHaveBegun(conversation)
        && !clue.Taken.Contains(conversation.Id)
        && !clue.Rivals.Any(rival => rival.CanHaveBegun(conversation));

    private IAgentHistoryReader? ReaderOf(string agentId) => _readers.FirstOrDefault(reader => reader.AgentId == agentId);

    private static AgentHistoryList List(IAgentHistoryReader reader, ConversationQuery query, CancellationToken cancellationToken = default)
    {
        try
        {
            return new AgentHistoryList([.. reader.List(query, cancellationToken).Select(OnlyWhereItsFolderIs)], []);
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
