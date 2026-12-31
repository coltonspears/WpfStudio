using WpfStudio.Core.Agents.History;

namespace WpfStudio.App.Features.Agents.Conversations;

/// <summary>
/// Turns conversations into Markdown that a person, another agent or another computer can use.
/// </summary>
public interface IConversationSharing
{
    /// <summary>
    /// Writes the whole conversation into WpfStudio's data folder and returns the file's path.
    /// </summary>
    Task<string> WriteAsync(AgentConversation conversation, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes as much of the conversation's end as an agent can take in at once, and returns the file's path.
    /// </summary>
    Task<string> WriteForAgentAsync(AgentConversation conversation, CancellationToken cancellationToken = default);

    /// <summary>
    /// Copies the conversation. False when another program holds the clipboard.
    /// </summary>
    Task<bool> TryCopyAsync(AgentConversation conversation, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves the conversation where the user chooses and returns the file's path; null when the user cancels.
    /// </summary>
    Task<string?> SaveAsync(AgentConversation conversation, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lets the user choose a file with a conversation; null when the user cancels.
    /// </summary>
    Task<string?> ChooseFileAsync();
}
