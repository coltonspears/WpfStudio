using System.Text.Json;

namespace WpfStudio.Core.Agents.History;

/// <summary>
/// Makes messages from the content that agents store.
/// </summary>
internal static class MessageText
{
    /// <summary>
    /// What the user typed in a message; null when the agent added all of it.
    /// </summary>
    public static AgentMessage? OfUser(JsonElement? content) => Create(AgentSpeaker.User, content.ContentTexts().Select(PromptText.Typed));

    /// <summary>
    /// What the agent wrote in a message; null when it holds only tool calls.
    /// </summary>
    public static AgentMessage? OfAgent(JsonElement? content) => Create(AgentSpeaker.Agent, content.ContentTexts());

    private static AgentMessage? Create(AgentSpeaker speaker, IEnumerable<string> texts)
    {
        var text = string.Join("\n\n", texts.Where(part => part.Length > 0)).Trim();

        return text.Length == 0 ? null : new AgentMessage(speaker, text);
    }
}
