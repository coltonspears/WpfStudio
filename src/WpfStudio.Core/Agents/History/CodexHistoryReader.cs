using System.Globalization;
using System.Text.Json;

namespace WpfStudio.Core.Agents.History;

/// <summary>
/// Reads Codex's conversations. Codex lists them in a database; each is a file of its own, which Codex compresses after a
/// while. Without a database it can use, this lists the files that aren't compressed.
/// </summary>
internal sealed class CodexHistoryReader(string root) : IAgentHistoryReader
{
    // A conversation that Codex started for a helper has an object as its source.
    private const string ThreadsQuery = """
        SELECT id, title, cwd, git_branch, created_at, updated_at, rollout_path
        FROM threads
        WHERE archived = 0 AND source NOT LIKE '{%'
        ORDER BY updated_at DESC
        """;

    private const string LongPathPrefix = @"\\?\";

    private static readonly string[] MessageMarkers = ["\"message\""];

    private readonly ConversationFiles _files = new(Describe);

    /// <inheritdoc/>
    public string AgentId => AgentCatalog.Codex;

    /// <inheritdoc/>
    public IReadOnlyList<AgentConversation> List(ConversationQuery query, CancellationToken cancellationToken = default)
    {
        if (Database() is not { } database)
        {
            return ListFiles(query, cancellationToken);
        }

        try
        {
            return
            [
                .. WindowsSqlite
                    .Query(database, ThreadsQuery, Describe)
                    .OfType<AgentConversation>()
                    .Where(query.Includes)
                    .Take(ConversationFiles.Limit)
            ];
        }
        catch (IOException)
        {
            // Another version of Codex can have other columns.
            var files = ListFiles(query, cancellationToken);
            if (files.Count == 0 && query.Id is not null)
            {
                // Only the database lists the compressed ones, so this one can still be there.
                throw;
            }

            return files;
        }
    }

    /// <inheritdoc/>
    public IEnumerable<AgentMessage> Read(AgentConversation conversation, CancellationToken cancellationToken = default) => JsonLines
        .ReadAll(conversation.Source, MessageMarkers, cancellationToken)
        .Select(Message)
        .OfType<AgentMessage>();

    // The number in the name goes up when Codex changes the tables, and the older files stay behind.
    private string? Database() => !Directory.Exists(root)
        ? null
        : Directory
            .EnumerateFiles(root, "state_*.sqlite")
            .MaxBy(path => int.TryParse(Path.GetFileNameWithoutExtension(path)["state_".Length..], CultureInfo.InvariantCulture, out var version) ? version : 0);

    private IReadOnlyList<AgentConversation> ListFiles(ConversationQuery query, CancellationToken cancellationToken = default)
    {
        var folder = Path.Combine(root, "sessions");
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var files = new DirectoryInfo(folder)
            .EnumerateFiles("rollout-*.jsonl", SearchOption.AllDirectories)
            .Where(file => query.CanBeIn(file.Name));

        return [.. _files.Describe(files, query, cancellationToken)];
    }

    private static AgentConversation? Describe(WindowsSqlite.SqliteRow row)
    {
        var title = PromptText.Title(row.Text(1));
        var source = WithoutPrefix(row.Text(6)) ?? "";
        if (row.Text(0) is not { } id || title.Length == 0)
        {
            return null;
        }

        return new AgentConversation
        {
            AgentId = AgentCatalog.Codex,
            Id = id,
            Title = title,
            Folder = WithoutPrefix(row.Text(2)),
            Branch = row.Text(3),
            Created = DateTimeOffset.FromUnixTimeSeconds(row.Number(4)),
            Updated = DateTimeOffset.FromUnixTimeSeconds(row.Number(5)),
            Source = source,
            CanRead = File.Exists(source)
        };
    }

    private static AgentConversation? Describe(FileInfo file)
    {
        var edges = JsonLines.ReadEdges(file.FullName);
        var session = edges.Head
            .FirstOrDefault(line => line.Text("type") == "session_meta")
            .Field("payload");
        var firstPrompt = edges.Head
            .Select(Message)
            .FirstOrDefault(message => message?.Speaker == AgentSpeaker.User);
        var title = PromptText.Title(firstPrompt?.Text);
        if (session is not { } details || details.Text("id") is not { } id || details.Field("source") is { ValueKind: JsonValueKind.Object } || title.Length == 0)
        {
            return null;
        }

        return new AgentConversation
        {
            AgentId = AgentCatalog.Codex,
            Id = id,
            Title = title,
            Folder = WithoutPrefix(details.Text("cwd")),
            Branch = details.Text("git", "branch"),
            Created = details.Time("timestamp") ?? file.CreationTimeUtc,
            Updated = edges.LastTime("timestamp") ?? file.LastWriteTimeUtc,
            Source = file.FullName
        };
    }

    private static AgentMessage? Message(JsonElement line)
    {
        if (line.Text("type") != "response_item" || line.Text("payload", "type") != "message")
        {
            return null;
        }

        return line.Text("payload", "role") switch
        {
            "user"      => MessageText.OfUser(line.Field("payload", "content")),
            "assistant" => MessageText.OfAgent(line.Field("payload", "content")),
            _           => null
        };
    }

    private static string? WithoutPrefix(string? path) =>
        path is not null && path.StartsWith(LongPathPrefix, StringComparison.Ordinal) ? path[LongPathPrefix.Length..] : path;
}
