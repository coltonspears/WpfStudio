namespace WpfStudio.Core.Agents.History;

/// <summary>
/// What came of looking for a session's conversation. Without one, <paramref name="Problem"/> says why it isn't known whether
/// there is one; when that is null too, there is none.
/// </summary>
public sealed record AgentConversationMatch(AgentConversation? Conversation, string? Problem = null);
