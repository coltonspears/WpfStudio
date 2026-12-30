using System.Text.Json;

namespace WpfStudio.Core.Agents.History;

/// <summary>
/// Reads the conversations of GitHub Copilot's terminal agent: a folder each, with everything that happened in one file.
/// </summary>
internal sealed class CopilotHistoryReader(string root) : IAgentHistoryReader
{
    private static readonly string[] MessageMarkers = ["\"user.message\"", "\"assistant.message\""];

    private readonly ConversationFiles _files = new(Describe);

    /// <inheritdoc/>
    public string AgentId => AgentCatalog.Copilot;

    /// <inheritdoc/>
    public IReadOnlyList<AgentConversation> List(AgentFolderScope? scope, CancellationToken cancellationToken = default)
    {
        var files = ConversationFiles.Folders(Path.Combine(root, "session-state"))
            .Select(session => new FileInfo(Path.Combine(session.FullName, "events.jsonl")))
            .Where(file => file.Exists);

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
        var context = edges.Head
            .FirstOrDefault(line => line.Text("type") == "session.start")
            .Field("data", "context");
        var firstPrompt = edges.Head
            .Select(Message)
            .FirstOrDefault(message => message?.Speaker == AgentSpeaker.User);
        var title = PromptText.Title(firstPrompt?.Text);
        if (file.Directory?.Name is not { } id || title.Length == 0)
        {
            return null;
        }

        return new AgentConversation
        {
            AgentId = AgentCatalog.Copilot,
            Id = id,
            Title = title,
            Folder = context?.Text("cwd"),
            Branch = context?.Text("branch"),
            Created = edges.FirstTime("timestamp") ?? file.CreationTimeUtc,
            Updated = edges.LastTime("timestamp") ?? file.LastWriteTimeUtc,
            Source = file.FullName
        };
    }

    private static AgentMessage? Message(JsonElement line) => line.Text("type") switch
    {
        "user.message"      => MessageText.OfUser(line.Field("data", "content")),
        "assistant.message" => MessageText.OfAgent(line.Field("data", "content")),
        _                   => null
    };
}
