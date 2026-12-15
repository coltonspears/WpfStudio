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
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>The command that registers the server with Claude Code.</summary>
    public static string ClaudeCode(Uri endpoint, string token) => $"claude mcp add --transport http {ServerName} {endpoint} --header \"Authorization: Bearer {token}\"";

    /// <summary>The <c>mcpServers</c> entry most clients read (a project's <c>.mcp.json</c>, Cursor, Claude Desktop, Windsurf).</summary>
    public static string McpServersJson(Uri endpoint, string token) => Document("mcpServers", endpoint, token);

    /// <summary>The <c>servers</c> entry of VS Code's <c>.vscode/mcp.json</c>.</summary>
    public static string VsCodeJson(Uri endpoint, string token) => Document("servers", endpoint, token);

    private static string Document(string root, Uri endpoint, string token) => new JsonObject
    {
        [root] = new JsonObject
        {
            [ServerName] = new JsonObject
            {
                ["type"] = "http",
                ["url"] = endpoint.ToString(),
                ["headers"] = new JsonObject { ["Authorization"] = "Bearer " + token },
            },
        },
    }.ToJsonString(Indented);
}
