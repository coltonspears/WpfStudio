namespace WpfStudio.Core.Agents;

/// <summary>
/// A tab of the Agents pane as it is remembered with its solution, so that its conversation can be taken up again later.
/// </summary>
public sealed record SavedAgentSession
{
    /// <summary>
    /// The tab, so that one still open isn't brought back a second time.
    /// </summary>
    public Guid Id { get; init; }

    /// <summary>
    /// The agent, as <see cref="CodingAgent.Id"/>.
    /// </summary>
    public string AgentId { get; init; } = "";

    /// <summary>
    /// The agent's id for the conversation; null when it wasn't known yet.
    /// </summary>
    public string? ConversationId { get; init; }

    /// <summary>
    /// The tab's title.
    /// </summary>
    public string Title { get; init; } = "";

    /// <summary>
    /// Whether the user chose the title, which then stays.
    /// </summary>
    public bool IsRenamed { get; init; }

    /// <summary>
    /// The folder the agent worked in.
    /// </summary>
    public string Folder { get; init; } = "";

    /// <summary>
    /// When the agent was started, which finds a conversation whose id isn't known.
    /// </summary>
    public DateTimeOffset Started { get; init; }
}
