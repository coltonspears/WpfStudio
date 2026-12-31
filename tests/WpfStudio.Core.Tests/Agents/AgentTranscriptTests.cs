using WpfStudio.Core.Agents;
using WpfStudio.Core.Agents.History;

namespace WpfStudio.Core.Tests.Agents;

public sealed class AgentTranscriptTests
{
    private static readonly AgentConversation Login = new()
    {
        AgentId = AgentCatalog.ClaudeCode,
        Id = "1",
        Title = "Fix the login",
        Folder = @"C:\Shop",
        Branch = "main",
        Updated = new DateTimeOffset(2026, 12, 28, 10, 5, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 28, 10, 5, 0))),
        Source = @"C:\1.jsonl"
    };

    private static readonly AgentMessage[] Messages =
    [
        new(AgentSpeaker.User, "It fails."),
        new(AgentSpeaker.Agent, "Which browser?"),
        new(AgentSpeaker.User, "All of them.")
    ];

    [Fact]
    public void ToMarkdownNamesTheConversationAndEachSpeaker()
    {
        var markdown = AgentTranscript.ToMarkdown(Login, "Claude Code", Messages);

        Assert.Equal("""
            # Fix the login

            A conversation with Claude Code, in `C:\Shop`, on branch `main`, last changed 2026-12-28 10:05.

            ## User

            It fails.

            ## Claude Code

            Which browser?

            ## User

            All of them.

            """, markdown, ignoreLineEndingDifferences: true);
    }

    [Theory]
    [InlineData(30, 1)]
    [InlineData(1, 2)]
    public void ToMarkdownLeavesOutTheOldestMessagesOfALongConversation(int longest, int leftOut)
    {
        var markdown = AgentTranscript.ToMarkdown(Login, "Claude Code", Messages, longest);

        Assert.Contains($"The first {leftOut} messages are left out", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("It fails.", markdown, StringComparison.Ordinal);
        Assert.Contains("All of them.", markdown, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Fix the login", "Fix the login.md")]
    [InlineData("Why does C:\\a\\b.cs fail?", "Why does C a b.cs fail.md")]
    [InlineData("A long title that was cut…", "A long title that was cut.md")]
    [InlineData("???", "Conversation.md")]
    public void FileNameIsOneWindowsAccepts(string title, string name) => Assert.Equal(name, AgentTranscript.FileName(Login with { Title = title }));
}
