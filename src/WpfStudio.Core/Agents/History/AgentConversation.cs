namespace WpfStudio.Core.Agents.History;

/// <summary>
/// A conversation that a coding agent keeps on this computer, whether it ran in WpfStudio, in a terminal or in the agent's own window.
/// </summary>
public sealed record AgentConversation
{
    /// <summary>
    /// The agent it was held with, as <see cref="CodingAgent.Id"/>.
    /// </summary>
    public required string AgentId { get; init; }

    /// <summary>
    /// The agent's own id for it, which continues it.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// The name the user or the agent gave it, otherwise the start of the first prompt.
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// The folder the agent worked in; null when the agent doesn't say.
    /// </summary>
    public string? Folder { get; init; }

    /// <summary>
    /// The Git branch it was held on; null when the agent doesn't say.
    /// </summary>
    public string? Branch { get; init; }

    /// <summary>
    /// When it began.
    /// </summary>
    public DateTimeOffset Created { get; init; }

    /// <summary>
    /// When something was last added to it.
    /// </summary>
    public DateTimeOffset Updated { get; init; }

    /// <summary>
    /// The file its messages are read from.
    /// </summary>
    public required string Source { get; init; }

    /// <summary>
    /// Whether the agent's terminal program can continue it. It can't when the conversation's folder is gone or, with Cursor,
    /// when it was held in Cursor's window.
    /// </summary>
    public bool CanResume { get; init; } = true;

    /// <summary>
    /// Whether its messages can be read. Codex compresses older ones, which only Codex can open.
    /// </summary>
    public bool CanRead { get; init; } = true;
}
