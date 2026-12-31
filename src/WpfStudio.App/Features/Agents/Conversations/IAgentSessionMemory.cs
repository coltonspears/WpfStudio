using WpfStudio.Core.Agents;
using WpfStudio.Core.Agents.History;

namespace WpfStudio.App.Features.Agents.Conversations;

/// <summary>
/// Remembers the tabs of the Agents pane with their solution, and which conversation each one holds.
/// </summary>
public interface IAgentSessionMemory
{
    /// <summary>
    /// The tabs remembered for a solution's folder whose conversations are there. Those of conversations that can't be read
    /// just now stay remembered without being returned.
    /// </summary>
    Task<IReadOnlyList<RememberedSession>> LoadAsync(string workspaceFolder, CancellationToken cancellationToken = default);

    /// <summary>
    /// Remembers a solution's tabs in place of the earlier ones. Does nothing until these have been loaded.
    /// </summary>
    Task SaveAsync(string workspaceFolder, IReadOnlyList<SavedAgentSession> tabs, CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds the conversation a session holds; null before its first prompt, or while it can't be told from another session's.
    /// </summary>
    Task<AgentConversation?> FindAsync(AgentConversationClue clue, CancellationToken cancellationToken = default);
}
