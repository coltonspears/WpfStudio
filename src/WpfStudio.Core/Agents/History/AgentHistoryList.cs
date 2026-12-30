namespace WpfStudio.Core.Agents.History;

/// <summary>
/// The conversations that were found, newest first, and a line for each agent whose conversations could not be read.
/// </summary>
public sealed record AgentHistoryList(IReadOnlyList<AgentConversation> Conversations, IReadOnlyList<string> Problems);
