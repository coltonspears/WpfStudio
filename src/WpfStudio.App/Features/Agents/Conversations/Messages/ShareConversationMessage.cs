using WpfStudio.Core.Agents.History;

namespace WpfStudio.App.Features.Agents.Conversations.Messages;

/// <summary>
/// Asks for a conversation as Markdown.
/// </summary>
public sealed record ShareConversationMessage(AgentConversation Conversation, ConversationShare Share);
