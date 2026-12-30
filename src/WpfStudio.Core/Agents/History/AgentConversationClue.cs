namespace WpfStudio.Core.Agents.History;

/// <summary>
/// What is known about a session whose conversation is looked for: its id, or else the folder it began in and when.
/// </summary>
public sealed record AgentConversationClue(string AgentId, string Folder, DateTimeOffset Started)
{
    /// <summary>
    /// The conversation's id where it is known.
    /// </summary>
    public string? ConversationId { get; init; }

    /// <summary>
    /// Conversations that belong to other sessions, by id.
    /// </summary>
    public IReadOnlyCollection<string> Taken { get; init; } = [];
}
