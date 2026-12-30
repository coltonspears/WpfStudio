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

    /// <summary>
    /// The other sessions of this agent in this folder whose conversations aren't known either. A conversation that one of
    /// them could have begun is left alone: nothing tells whose it is, and the wrong one would be resumed.
    /// </summary>
    public IReadOnlyCollection<AgentRun> Rivals { get; init; } = [];
}
