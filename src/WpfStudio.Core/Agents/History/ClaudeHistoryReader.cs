using System.Text.Json;

namespace WpfStudio.Core.Agents.History;

/// <summary>
/// Reads Claude Code's conversations: one file each, in a folder named after the folder it was held in.
/// </summary>
internal sealed class ClaudeHistoryReader(string root) : IAgentHistoryReader
{
    // Claude Code cuts longer folder names here and adds a hash.
    private const int LongestFolderName = 200;

    private static readonly string[] MessageMarkers = ["\"user\"", "\"assistant\""];

    private readonly ConversationFiles _files = new(Describe);

    /// <inheritdoc/>
    public string AgentId => AgentCatalog.ClaudeCode;

    /// <inheritdoc/>
    public IReadOnlyList<AgentConversation> List(AgentFolderScope? scope, CancellationToken cancellationToken = default)
    {
        var prefix = scope is null ? "" : FolderName(scope.Root);
        prefix = prefix[..Math.Min(prefix.Length, LongestFolderName)];
        var files = ConversationFiles.Folders(Path.Combine(root, "projects"))
            .Where(folder => folder.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .SelectMany(folder => folder.EnumerateFiles("*.jsonl"));

        return
        [
            .. _files
                .Describe(files, cancellationToken)
                .Where(conversation => scope is null || scope.Includes(conversation.Folder))
        ];
    }

    /// <inheritdoc/>
    public IEnumerable<AgentMessage> Read(AgentConversation conversation, CancellationToken cancellationToken = default) => JsonLines
        .ReadAll(conversation.Source, MessageMarkers, cancellationToken)
        .Select(Message)
        .OfType<AgentMessage>();

    private static AgentConversation? Describe(FileInfo file)
    {
        var edges = JsonLines.ReadEdges(file.FullName);
        var firstPrompt = edges.Head
            .Select(Message)
            .FirstOrDefault(message => message?.Speaker == AgentSpeaker.User);
        var title = PromptText.Title(edges.Last("customTitle") ?? edges.Last("aiTitle") ?? firstPrompt?.Text ?? edges.Last("lastPrompt"));
        if (title.Length == 0)
        {
            return null;
        }

        return new AgentConversation
        {
            AgentId = AgentCatalog.ClaudeCode,
            Id = Path.GetFileNameWithoutExtension(file.Name),
            Title = title,
            Folder = Folder(edges, file.Directory?.Name),
            Branch = edges.Last("gitBranch"),
            Created = edges.FirstTime("timestamp") ?? file.CreationTimeUtc,
            Updated = edges.LastTime("timestamp") ?? file.LastWriteTimeUtc,
            Source = file.FullName
        };
    }

    private static AgentMessage? Message(JsonElement line)
    {
        if (line.IsSet("isMeta") || line.IsSet("isSidechain") || line.IsSet("isCompactSummary"))
        {
            return null;
        }

        return line.Text("type") switch
        {
            "user"      => MessageText.OfUser(line.Field("message", "content")),
            "assistant" => MessageText.OfAgent(line.Field("message", "content")),
            _           => null
        };
    }

    // The agent can change its folder on the way. It is found again only from the one it was started in, which names the file's folder.
    private static string? Folder(JsonEdges edges, string? folderName)
    {
        var folders = edges.Head
            .Concat(edges.Tail)
            .Select(line => line.Text("cwd"))
            .OfType<string>()
            .Distinct()
            .ToList();

        return folders.FirstOrDefault(folder => string.Equals(FolderName(folder), folderName, StringComparison.OrdinalIgnoreCase)) ?? folders.FirstOrDefault();
    }

    private static string FolderName(string folder) => string.Concat(folder.Select(letter => char.IsAsciiLetterOrDigit(letter) ? letter : '-'));
}
