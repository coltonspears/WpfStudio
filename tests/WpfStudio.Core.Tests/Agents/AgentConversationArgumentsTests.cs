using WpfStudio.Core.Agents;

namespace WpfStudio.Core.Tests.Agents;

public sealed class AgentConversationArgumentsTests
{
    [Theory]
    [InlineData(AgentCatalog.ClaudeCode, "--resume 1f-2")]
    [InlineData(AgentCatalog.Codex, "resume 1f-2")]
    [InlineData(AgentCatalog.Cursor, "--resume 1f-2")]
    [InlineData(AgentCatalog.Copilot, "--resume 1f-2")]
    [InlineData(AgentCatalog.Opencode, "--session 1f-2")]
    public void ResumingNamesTheConversationTheWayTheAgentWantsIt(string agent, string arguments) => Assert.Equal(arguments, Agent(agent).Resuming("1f-2").Arguments);

    [Fact]
    public void ResumingKeepsTheUsersArguments() =>
        Assert.Equal("--model opus --resume 1f-2", (Agent(AgentCatalog.ClaudeCode) with { Arguments = "--model opus" }).Resuming("1f-2").Arguments);

    [Theory]
    [InlineData("")]
    [InlineData("1 & calc")]
    [InlineData("--dangerous")]
    [InlineData("a\"b")]
    public void ResumingRefusesWhatIsNotAnId(string id) => Assert.Throws<ArgumentException>(() => Agent(AgentCatalog.ClaudeCode).Resuming(id));

    [Fact]
    public void BeginningChoosesTheIdWhereTheAgentLetsIt()
    {
        Assert.Equal("--session-id 1f-2", Agent(AgentCatalog.ClaudeCode).Beginning("1f-2")?.Arguments);
        Assert.Null(Agent(AgentCatalog.Codex).Beginning("1f-2"));
    }

    [Theory]
    [InlineData("--continue")]
    [InlineData("--model opus -r abc")]
    [InlineData("--session-id=abc")]
    public void BeginningLeavesTheUsersOwnChoiceAlone(string arguments) =>
        Assert.Null((Agent(AgentCatalog.ClaudeCode) with { Arguments = arguments }).Beginning("1f-2"));

    private static CodingAgent Agent(string id) => AgentCatalog.BuiltIn.Single(agent => agent.Id == id);
}
