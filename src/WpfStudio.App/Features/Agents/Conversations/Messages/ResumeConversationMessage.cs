using WpfStudio.Core.Agents.History;

namespace WpfStudio.App.Features.Agents.Conversations.Messages;

/// <summary>
/// Asks the Agents pane to continue a conversation with the agent it was held with.
/// </summary>
public sealed record ResumeConversationMessage(AgentConversation Conversation);
