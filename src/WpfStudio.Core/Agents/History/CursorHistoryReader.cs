using System.Text.Json;
using WpfStudio.Core.IO;

namespace WpfStudio.Core.Agents.History;

/// <summary>
/// Reads Cursor's conversations. The transcripts of its window and of its terminal agent lie together; only the terminal
/// agent's have a note about where they were held, and only those can be continued in a terminal.
/// </summary>
internal sealed class CursorHistoryReader(string root) : IAgentHistoryReader
{
    private static readonly string[] MessageMarkers = ["\"role\""];

    private readonly ConversationFiles _files = new(Describe);

    /// <inheritdoc/>
    public string AgentId => AgentCatalog.Cursor;

    /// <inheritdoc/>
    public IReadOnlyList<AgentConversation> List(ConversationQuery query, CancellationToken cancellationToken = default)
    {
        var chats = ConversationFiles.Folders(Path.Combine(root, "chats"))
            .SelectMany(workspace => workspace.EnumerateDirectories())
            .ToDictionary(chat => chat.Name, chat => Path.Combine(chat.FullName, "meta.json"), StringComparer.OrdinalIgnoreCase);
        var files = ConversationFiles.Folders(Path.Combine(root, "projects"))
            .Where(project => query.Scope is null || IsNear(project.Name, query.Scope))
            .SelectMany(project => ConversationFiles.Folders(Path.Combine(project.FullName, "agent-transcripts")))
            .Where(transcript => query.CanBeIn(transcript.Name))
            .Select(transcript => new FileInfo(Path.Combine(transcript.FullName, transcript.Name + ".jsonl")))
            .Where(file => file.Exists);

        // A transcript doesn't say where it was held, so the folder is compared once it is known.
        return
        [
            .. _files
                .Describe(files, query with { Scope = null }, cancellationToken)
                .Select(conversation => chats.TryGetValue(conversation.Id, out var note) ? WithNote(conversation, note, query) : WithoutNote(conversation, query.Scope))
                .Where(query.Includes)
        ];
    }

    /// <inheritdoc/>
    public IEnumerable<AgentMessage> Read(AgentConversation conversation, CancellationToken cancellationToken = default) => JsonLines
        .ReadAll(conversation.Source, MessageMarkers, cancellationToken)
        .Select(Message)
        .OfType<AgentMessage>();

    private static AgentConversation? Describe(FileInfo file)
    {
        var firstPrompt = JsonLines.ReadEdges(file.FullName).Head
            .Select(Message)
            .FirstOrDefault(message => message?.Speaker == AgentSpeaker.User);
        var title = PromptText.Title(firstPrompt?.Text);
        if (title.Length == 0)
        {
            return null;
        }

        return new AgentConversation
        {
            AgentId = AgentCatalog.Cursor,
            Id = Path.GetFileNameWithoutExtension(file.Name),
            Title = title,
            Created = file.CreationTimeUtc,
            Updated = file.LastWriteTimeUtc,
            Source = file.FullName,
            CanResume = false
        };
    }

    private static AgentConversation WithNote(AgentConversation conversation, string path, ConversationQuery query)
    {
        try
        {
            using var note = JsonDocument.Parse(SharedFile.ReadAllText(path));

            return conversation with
            {
                Folder = note.RootElement.Text("cwd"),
                Created = note.RootElement.Time("createdAtMs") ?? conversation.Created,
                Updated = note.RootElement.Time("updatedAtMs") ?? conversation.Updated,
                CanResume = true
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return query.Id is null ? conversation : throw new IOException("Cursor's note about it could not be read: " + error.Message, error);
        }
    }

    private static AgentConversation WithoutNote(AgentConversation conversation, AgentFolderScope? scope)
    {
        var project = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(conversation.Source))));
        string?[] folders = [scope?.Folder, scope?.Root];

        return conversation with
        {
            Folder = folders.FirstOrDefault(folder => folder is not null && string.Equals(FolderName(folder), project, StringComparison.OrdinalIgnoreCase))
        };
    }

    private static bool IsNear(string project, AgentFolderScope scope)
    {
        var name = FolderName(scope.Root);

        return project.Equals(name, StringComparison.OrdinalIgnoreCase) || project.StartsWith(name + "-", StringComparison.OrdinalIgnoreCase);
    }

    // Everything between letters and digits becomes one hyphen, so the folder can't be read back from the name.
    private static string FolderName(string folder) => string.Join('-', folder
        .Split([.. folder.Where(letter => !char.IsAsciiLetterOrDigit(letter)).Distinct()], StringSplitOptions.RemoveEmptyEntries));

    private static AgentMessage? Message(JsonElement line) => line.Text("role") switch
    {
        "user"      => MessageText.OfUser(line.Field("message", "content")),
        "assistant" => MessageText.OfAgent(line.Field("message", "content")),
        _           => null
    };
}
