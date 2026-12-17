using System.Text.Json;

namespace WpfStudio.Mcp.Tests;

/// <summary>WpfStudio's entry in a configuration file that belongs to another program, such as Cursor's mcp.json in the user's home folder.</summary>
public sealed class McpClientFileTests
{
    private static readonly Uri Endpoint = new("http://127.0.0.1:47631/mcp");
    private const string Token = "token-one";

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \r\n ")]
    [InlineData("{}")]
    public void AnAbsentOrEmptyFileBecomesOneThatNamesOnlyWpfStudio(string? existing)
    {
        Assert.Equal(McpClientFileState.Missing, McpClientFile.State(existing, Endpoint, Token));

        Assert.True(McpClientFile.TryAdd(existing, Endpoint, Token, out var updated));

        // The same text the settings page offers for pasting, so the two can never disagree about Cursor's notation.
        Assert.Equal(McpClientSetup.CursorJson(Endpoint, Token), updated);
        Assert.Equal(McpClientFileState.Current, McpClientFile.State(updated, Endpoint, Token));
    }

    [Fact]
    public void AddingKeepsEverythingElseInTheFile()
    {
        const string existing = """
            {
              "theme": "dark",
              "mcpServers": {
                "github": { "command": "npx", "args": ["-y", "@modelcontextprotocol/server-github"], "env": { "GITHUB_TOKEN": "ghp_x" } },
                "docs": { "url": "https://example.com/mcp?a=1&b=<2>", "headers": { "X-Name": "Zoë" } }
              },
              "other": [1, 2.50, null, true]
            }
            """;

        Assert.True(McpClientFile.TryAdd(existing, Endpoint, Token, out var updated));

        var root = Parse(updated);
        Assert.Equal(["theme", "mcpServers", "other"], root.EnumerateObject().Select(property => property.Name));
        Assert.Equal(["github", "docs", "wpfstudio"], root.GetProperty("mcpServers").EnumerateObject().Select(property => property.Name));
        static string Compact(JsonElement element) => string.Concat(element.GetRawText().Where(c => !char.IsWhiteSpace(c)));
        Assert.Equal(Compact(Parse(existing).GetProperty("mcpServers").GetProperty("github")), Compact(root.GetProperty("mcpServers").GetProperty("github")));
        Assert.Equal("ghp_x", root.GetProperty("mcpServers").GetProperty("github").GetProperty("env").Str("GITHUB_TOKEN"));
        Assert.Equal("https://example.com/mcp?a=1&b=<2>", root.GetProperty("mcpServers").GetProperty("docs").Str("url"));
        Assert.Equal("Zoë", root.GetProperty("mcpServers").GetProperty("docs").GetProperty("headers").Str("X-Name"));
        Assert.Equal("[1,2.50,null,true]", Compact(root.GetProperty("other")));
        // Written for a person to read: no \u escapes for what the user typed.
        Assert.Contains("Zoë", updated, StringComparison.Ordinal);
        Assert.Contains("a=1&b=<2>", updated, StringComparison.Ordinal);
        var server = root.GetProperty("mcpServers").GetProperty("wpfstudio");
        Assert.Equal(["url", "headers"], server.EnumerateObject().Select(property => property.Name));
        Assert.Equal(("http://127.0.0.1:47631/mcp", "Bearer token-one"), (server.Str("url"), server.GetProperty("headers").Str("Authorization")));
    }

    [Fact]
    public void AnEntryWithAnOldTokenOrAddressIsOutdatedAndAddingReplacesIt()
    {
        Assert.True(McpClientFile.TryAdd("""{ "mcpServers": { "first": { "command": "a" } } }""", Endpoint, "token-old", out var before));
        Assert.Equal(McpClientFileState.Outdated, McpClientFile.State(before, Endpoint, Token));
        Assert.Equal(McpClientFileState.Outdated, McpClientFile.State(before, new Uri("http://127.0.0.1:5000/mcp"), "token-old"));
        Assert.Equal(McpClientFileState.Current, McpClientFile.State(before, Endpoint, "token-old"));

        Assert.True(McpClientFile.TryAdd(before, Endpoint, Token, out var after));

        Assert.Equal(McpClientFileState.Current, McpClientFile.State(after, Endpoint, Token));
        Assert.DoesNotContain("token-old", after, StringComparison.Ordinal);
        Assert.Equal(["first", "wpfstudio"], Parse(after).GetProperty("mcpServers").EnumerateObject().Select(property => property.Name));

        // An entry someone wrote by hand in another shape is still WpfStudio's to replace.
        foreach (string entry in (string[])["\"text\"", "{ \"url\": 5 }", "{ \"url\": \"http://127.0.0.1:47631/mcp\" }", "{ \"url\": \"a\", \"url\": \"b\" }", "null"])
        {
            string odd = "{ \"mcpServers\": { \"wpfstudio\": " + entry + " } }";
            Assert.Equal(McpClientFileState.Outdated, McpClientFile.State(odd, Endpoint, Token));
            Assert.True(McpClientFile.TryAdd(odd, Endpoint, Token, out var repaired));
            Assert.Equal(McpClientFileState.Current, McpClientFile.State(repaired, Endpoint, Token));
        }
    }

    [Fact]
    public void RemovingTakesOutOnlyWpfStudio()
    {
        Assert.True(McpClientFile.TryAdd("""{ "mcpServers": { "first": { "command": "a" } }, "keep": 1 }""", Endpoint, Token, out var added));

        Assert.True(McpClientFile.TryRemove(added, out var removed));

        Assert.NotNull(removed);
        Assert.Equal(McpClientFileState.Missing, McpClientFile.State(removed, Endpoint, Token));
        Assert.Equal(["first"], Parse(removed).GetProperty("mcpServers").EnumerateObject().Select(property => property.Name));
        Assert.Equal(1, Parse(removed).GetProperty("keep").GetInt32());
        Assert.DoesNotContain(Token, removed, StringComparison.Ordinal);

        // Nothing to remove means nothing to write, so a file WpfStudio never touched keeps its formatting.
        foreach (string? untouched in (string?[])[null, "", "{}", """{ "mcpServers": { "first": {} } }""", removed])
        {
            Assert.True(McpClientFile.TryRemove(untouched, out var nothing));
            Assert.Null(nothing);
        }
    }

    [Theory]
    [InlineData("{ \"mcpServers\": { \"a\": {} }")]                           // cut off
    [InlineData("// my servers\n{ \"mcpServers\": {} }")]                     // a comment a rewrite would lose
    [InlineData("{ \"mcpServers\": { \"a\": {}, } }")]                        // a trailing comma
    [InlineData("[]")]
    [InlineData("\"text\"")]
    [InlineData("null")]
    [InlineData("{ \"mcpServers\": [] }")]
    [InlineData("{ \"mcpServers\": null }")]
    [InlineData("{ \"mcpServers\": \"none\" }")]
    [InlineData("{ \"mcpServers\": {}, \"mcpServers\": {} }")]
    [InlineData("{ \"mcpServers\": { \"a\": {}, \"a\": {} } }")]
    public void AFileThatIsNotTheExpectedJsonIsLeftAlone(string existing)
    {
        Assert.Equal(McpClientFileState.Unreadable, McpClientFile.State(existing, Endpoint, Token));
        Assert.False(McpClientFile.TryAdd(existing, Endpoint, Token, out var added));
        Assert.Equal("", added);
        Assert.False(McpClientFile.TryRemove(existing, out var removed));
        Assert.Null(removed);
    }

    [Fact]
    public void CursorsFileIsTheOneInTheUsersHomeFolder()
    {
        string home = Path.Combine(Path.GetTempPath(), "home of ada");
        Assert.Equal(Path.Combine(home, ".cursor", "mcp.json"), McpClientFile.CursorPath(home));
    }
}
