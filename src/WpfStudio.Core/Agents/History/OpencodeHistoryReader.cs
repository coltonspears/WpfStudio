using System.Text.Json;

namespace WpfStudio.Core.Agents.History;

/// <summary>
/// Reads opencode's conversations, all of which are in one database.
/// </summary>
internal sealed class OpencodeHistoryReader(string root) : IAgentHistoryReader
{
    // A session with a parent is one that opencode started for a helper.
    private const string SessionsQuery = """
        SELECT id, title, directory, time_created, time_updated
        FROM session
        WHERE parent_id IS NULL AND time_archived IS NULL
        ORDER BY time_updated DESC
        """;

    private const string MessagesQuery = """
        SELECT message.data, part.data
        FROM part JOIN message ON message.id = part.message_id
        WHERE part.session_id = ?
        ORDER BY message.time_created, message.id, part.id
        """;

    private readonly string _database = Path.Combine(root, "opencode.db");

    /// <inheritdoc/>
    public string AgentId => AgentCatalog.Opencode;

    /// <inheritdoc/>
    public IReadOnlyList<AgentConversation> List(AgentFolderScope? scope, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_database))
        {
            return [];
        }

        return
        [
            .. WindowsSqlite
                .Query(_database, SessionsQuery, Describe)
                .OfType<AgentConversation>()
                .Where(conversation => scope is null || scope.Includes(conversation.Folder))
                .Take(ConversationFiles.Limit)
        ];
    }

    /// <inheritdoc/>
    public IEnumerable<AgentMessage> Read(AgentConversation conversation, CancellationToken cancellationToken = default) => WindowsSqlite
        .Query(_database, MessagesQuery, row => Message(row.Text(0), row.Text(1)), conversation.Id)
        .OfType<AgentMessage>();

    private AgentConversation? Describe(WindowsSqlite.SqliteRow row)
    {
        var title = PromptText.Title(row.Text(1));
        if (row.Text(0) is not { } id || title.Length == 0)
        {
            return null;
        }

        return new AgentConversation
        {
            AgentId = AgentCatalog.Opencode,
            Id = id,
            Title = title,
            Folder = row.Text(2),
            Created = DateTimeOffset.FromUnixTimeMilliseconds(row.Number(3)),
            Updated = DateTimeOffset.FromUnixTimeMilliseconds(row.Number(4)),
            Source = _database
        };
    }

    private static AgentMessage? Message(string? message, string? part)
    {
        try
        {
            using var details = JsonDocument.Parse(message ?? "{}");
            using var content = JsonDocument.Parse(part ?? "{}");
            if (content.RootElement.Text("type") != "text" || content.RootElement.IsSet("synthetic"))
            {
                return null;
            }

            return details.RootElement.Text("role") switch
            {
                "user"      => MessageText.OfUser(content.RootElement.Field("text")),
                "assistant" => MessageText.OfAgent(content.RootElement.Field("text")),
                _           => null
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
