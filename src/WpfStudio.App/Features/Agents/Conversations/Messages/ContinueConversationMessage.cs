using WpfStudio.Core.Agents.History;

namespace WpfStudio.App.Features.Agents.Conversations.Messages;

/// <summary>
/// Asks the Agents pane to start a new session that goes on from a conversation, with any agent.
/// </summary>
public sealed record ContinueConversationMessage(AgentConversation Conversation, string AgentId);
