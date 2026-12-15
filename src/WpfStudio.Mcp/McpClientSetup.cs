using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WpfStudio.Mcp;

/// <summary>
/// What a user pastes into an agent to connect it. Every client reads the same two facts, the address and the
/// bearer token, in its own notation.
/// </summary>
public static class McpClientSetup
{
    public const string ServerName = "wpfstudio";
    // The default encoder writes everything outside ASCII, and a few ASCII characters, as \uXXXX: right for a page of HTML,
    // wrong for text a person reads and pastes into a configuration file. The settings page shows this text with the
    // token masked by bullets, and each bullet came out as \u2022.
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The command that registers the server with Claude Code.</summary>
    public static string ClaudeCode(Uri endpoint, string token) => $"claude mcp add --transport http {ServerName} {endpoint} --header \"Authorization: Bearer {token}\"";

    /// <summary>The <c>mcpServers</c> entry of a project's <c>.mcp.json</c>, which Claude Code reads.</summary>
    public static string McpServersJson(Uri endpoint, string token) => Document("mcpServers", "http", endpoint, token);

    /// <summary>
    /// The <c>mcpServers</c> entry of Cursor's <c>.cursor/mcp.json</c> (in a project, or in the user's home folder for every
    /// project). Cursor tells a remote server from a local one by the <c>url</c>; its entries carry no <c>type</c>.
    /// </summary>
    public static string CursorJson(Uri endpoint, string token) => Document("mcpServers", null, endpoint, token);

    /// <summary>The <c>servers</c> entry of VS Code's <c>.vscode/mcp.json</c>.</summary>
    public static string VsCodeJson(Uri endpoint, string token) => Document("servers", "http", endpoint, token);

    private static string Document(string root, string? type, Uri endpoint, string token)
    {
        var server = new JsonObject();
        if (type is not null) server["type"] = type;
        server["url"] = endpoint.ToString();
        server["headers"] = new JsonObject { ["Authorization"] = "Bearer " + token };
        return new JsonObject { [root] = new JsonObject { [ServerName] = server } }.ToJsonString(Indented);
    }
}
