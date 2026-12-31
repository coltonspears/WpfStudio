using System.Globalization;
using System.Text;

namespace WpfStudio.Core.Agents.History;

/// <summary>
/// Writes a conversation as Markdown, for a person to read or for another agent to go on from.
/// </summary>
public static class AgentTranscript
{
    /// <summary>
    /// The conversation as Markdown. With a <paramref name="longest"/> number of characters the oldest messages are left out,
    /// and the text says so.
    /// </summary>
    public static string ToMarkdown(AgentConversation conversation, string agentName, IReadOnlyList<AgentMessage> messages, int longest = int.MaxValue)
    {
        var kept = Newest(messages, longest);
        var text = new StringBuilder();
        text.Append("# ").AppendLine(conversation.Title);
        text.AppendLine();
        text.AppendLine(About(conversation, agentName));
        if (kept.Count < messages.Count)
        {
            text.AppendLine();
            text.AppendLine(CultureInfo.InvariantCulture, $"The first {messages.Count - kept.Count} messages are left out because the conversation is long.");
        }

        foreach (var message in kept)
        {
            text.AppendLine();
            text.Append("## ").AppendLine(message.Speaker == AgentSpeaker.User ? "User" : agentName);
            text.AppendLine();
            text.AppendLine(message.Text.ReplaceLineEndings());
        }

        return text.ToString();
    }

    /// <summary>
    /// A file name for the conversation's Markdown.
    /// </summary>
    public static string FileName(AgentConversation conversation)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = string.Concat(conversation.Title.TrimEnd('…').Select(letter => invalid.Contains(letter) ? ' ' : letter));
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        return string.Join(' ', words).TrimEnd('.') is { Length: > 0 } title ? title + ".md" : "Conversation.md";
    }

    private static string About(AgentConversation conversation, string agentName)
    {
        var updated = conversation.Updated.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        string?[] parts =
        [
            "A conversation with " + agentName,
            conversation.Folder is null ? null : "in `" + conversation.Folder + "`",
            conversation.Branch is null ? null : "on branch `" + conversation.Branch + "`",
            "last changed " + updated
        ];

        return string.Join(", ", parts.OfType<string>()) + ".";
    }

    private static IReadOnlyList<AgentMessage> Newest(IReadOnlyList<AgentMessage> messages, int longest)
    {
        var length = 0L;
        var newest = messages
            .Reverse()
            .TakeWhile(message => (length += message.Text.Length) <= longest)
            .Reverse()
            .ToList();

        // One message alone can be too long, and a transcript without any would say nothing.
        return newest.Count == 0 ? [.. messages.TakeLast(1)] : newest;
    }
}
