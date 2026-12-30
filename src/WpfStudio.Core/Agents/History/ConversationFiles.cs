using System.Collections.Concurrent;

namespace WpfStudio.Core.Agents.History;

/// <summary>
/// Describes the newest files among an agent's conversations, and remembers each description until its file changes.
/// </summary>
internal sealed class ConversationFiles(Func<FileInfo, AgentConversation?> describe)
{
    /// <summary>
    /// The most conversations of one agent that are listed.
    /// </summary>
    public const int Limit = 300;

    private readonly ConcurrentDictionary<string, Described> _described = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Describes the newest of <paramref name="files"/> that <paramref name="query"/> asks for. A file without a conversation in it is left out.
    /// </summary>
    public IEnumerable<AgentConversation> Describe(IEnumerable<FileInfo> files, ConversationQuery query, CancellationToken cancellationToken = default)
    {
        var newest = files
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .Take(Limit);

        foreach (var file in newest)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Describe(file, query) is { } conversation && query.Includes(conversation))
            {
                yield return conversation;
            }
        }
    }

    /// <summary>
    /// The folders in <paramref name="folder"/>; none when it doesn't exist.
    /// </summary>
    public static IEnumerable<DirectoryInfo> Folders(string folder) =>
        Directory.Exists(folder) ? new DirectoryInfo(folder).EnumerateDirectories() : [];

    private AgentConversation? Describe(FileInfo file, ConversationQuery query)
    {
        try
        {
            if (_described.TryGetValue(file.FullName, out var known) && known.Length == file.Length && known.Written == file.LastWriteTimeUtc)
            {
                return known.Conversation;
            }

            var conversation = describe(file);
            _described[file.FullName] = new Described(file.Length, file.LastWriteTimeUtc, conversation);

            return conversation;
        }
        catch (Exception error) when (query.Id is null && error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private sealed record Described(long Length, DateTime Written, AgentConversation? Conversation);
}
