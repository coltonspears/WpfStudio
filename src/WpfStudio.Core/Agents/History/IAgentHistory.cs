namespace WpfStudio.Core.Agents.History;

/// <summary>
/// The conversations that the coding agents on this computer keep. They are only ever read: each agent's files stay its own.
/// </summary>
public interface IAgentHistory
{
    /// <summary>
    /// Lists the conversations of every agent, newest first; only those held in <paramref name="scope"/> when it is given.
    /// </summary>
    Task<AgentHistoryList> ListAsync(AgentFolderScope? scope, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads what was said in a conversation.
    /// </summary>
    Task<IReadOnlyList<AgentMessage>> ReadAsync(AgentConversation conversation, CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds the conversation a session began or continued; null when there is none, as before the first prompt.
    /// </summary>
    Task<AgentConversation?> FindAsync(AgentConversationClue clue, CancellationToken cancellationToken = default);
}
