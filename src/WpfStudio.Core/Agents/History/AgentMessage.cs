namespace WpfStudio.Core.Agents.History;

/// <summary>
/// One message of a conversation, without the tool calls and the context an agent adds on its own.
/// </summary>
public sealed record AgentMessage(AgentSpeaker Speaker, string Text);
