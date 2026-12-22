using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WpfStudio.Mcp;

/// <summary>How WpfStudio's entry stands in a client's own configuration file.</summary>
public enum McpClientFileState
{
    /// <summary>There is no file, or it does not name WpfStudio.</summary>
    Missing,
    /// <summary>The entry has this server's address and token.</summary>
    Current,
    /// <summary>The entry is there with another address or token, as after the token was replaced.</summary>
    Outdated,
    /// <summary>The file is not the JSON this code understands, so it is left alone.</summary>
    Unreadable
}

/// <summary>
/// Adds WpfStudio to, and removes it from, a configuration file that belongs to another program and holds the user's
/// other servers. Everything else in the file is kept. A file that does not parse strictly is never rewritten: it
/// may hold comments or a half-finished edit that a rewrite would destroy.
/// </summary>
public static class McpClientFile
{
    private const string Servers = "mcpServers";
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Cursor's file for every project. The one inside a project is never written, since it would put the token in the repository.</summary>
    public static string CursorPath(string userHome) => Path.Combine(userHome, ".cursor", "mcp.json");

    /// <param name="existing">The file's text, or null when there is no file.</param>
    public static McpClientFileState State(string? existing, Uri endpoint, string token)
    {
        if (!TryRead(existing, out var root)) return McpClientFileState.Unreadable;
        if (root[Servers] is not JsonObject servers || !servers.TryGetPropertyValue(McpClientSetup.ServerName, out var entry)) return McpClientFileState.Missing;
        try
        {
            return entry is JsonObject server
                && Text(server["url"]) == endpoint.ToString()
                && server["headers"] is JsonObject headers && Text(headers["Authorization"]) == "Bearer " + token
                ? McpClientFileState.Current
                : McpClientFileState.Outdated;
        }
        // An entry that repeats a name is WpfStudio's own to replace.
        catch (ArgumentException)
        {
            return McpClientFileState.Outdated;
        }
    }

    /// <summary>The file's text with WpfStudio's entry added or replaced, in Cursor's notation. False when the file cannot be read as JSON.</summary>
    public static bool TryAdd(string? existing, Uri endpoint, string token, out string updated)
    {
        updated = "";
        if (!TryRead(existing, out var root)) return false;
        if (root[Servers] is not JsonObject servers) root[Servers] = servers = new JsonObject();
        servers[McpClientSetup.ServerName] = new JsonObject
        {
            ["url"] = endpoint.ToString(),
            ["headers"] = new JsonObject { ["Authorization"] = "Bearer " + token }
        };
        updated = root.ToJsonString(Indented);
        return true;
    }

    /// <summary>
    /// The file's text without WpfStudio's entry. False when the file cannot be read as JSON; <paramref name="updated"/>
    /// is null when the file does not name WpfStudio, so there is nothing to write.
    /// </summary>
    public static bool TryRemove(string? existing, out string? updated)
    {
        updated = null;
        if (!TryRead(existing, out var root)) return false;
        if (root[Servers] is JsonObject servers && servers.Remove(McpClientSetup.ServerName)) updated = root.ToJsonString(Indented);
        return true;
    }

    private static bool TryRead(string? text, out JsonObject root)
    {
        root = new JsonObject();
        if (string.IsNullOrWhiteSpace(text)) return true;
        try
        {
            if (JsonNode.Parse(text) is not JsonObject parsed) return false;
            // A servers member of another type is not something to overwrite. Reading it also surfaces duplicate names, which the parser only reports on first use.
            if (parsed.TryGetPropertyValue(Servers, out var servers) && servers is not JsonObject) return false;
            if (servers is JsonObject entries) _ = entries.Count;
            root = parsed;
            return true;
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
