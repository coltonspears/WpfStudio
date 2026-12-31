using WpfStudio.Core.Agents;
using WpfStudio.Core.Agents.History;

namespace WpfStudio.App.Features.Agents.Conversations;

/// <summary>
/// A tab from the last time the solution was open, with the conversation it can take up again.
/// </summary>
public sealed record RememberedSession(SavedAgentSession Tab, AgentConversation Conversation);
