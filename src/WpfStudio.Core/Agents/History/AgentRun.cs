namespace WpfStudio.Core.Agents.History;

/// <summary>
/// The time a session ran, which tells the conversations it could have begun from the others in its folder.
/// </summary>
public sealed record AgentRun(DateTimeOffset Began)
{
    // A conversation is written down a moment before or after the time WpfStudio notes for the session.
    private static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(5);

    /// <summary>
    /// When it ended; null while it runs, or when that isn't known.
    /// </summary>
    public DateTimeOffset? Ended { get; init; }

    /// <summary>
    /// Whether the conversation began while the session ran.
    /// </summary>
    public bool CanHaveBegun(AgentConversation conversation) =>
        conversation.Created >= Began - Tolerance
        && (Ended is null || conversation.Created <= Ended + Tolerance);
}
