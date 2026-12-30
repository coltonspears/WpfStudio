namespace WpfStudio.Core.Agents;

/// <summary>
/// Tells an agent's program which conversation to continue or to begin.
/// </summary>
public static class AgentConversationArguments
{
    // Where the user's own arguments choose a conversation, a second choice would stop the program.
    private static readonly string[] OwnChoices = ["--resume", "-r", "--continue", "-c", "--session-id"];

    /// <summary>
    /// The agent with the arguments that continue the conversation <paramref name="id"/>.
    /// </summary>
    public static CodingAgent Resuming(this CodingAgent agent, string id) => agent.With(agent.ResumeArguments, id);

    /// <summary>
    /// The agent with the arguments that give its next conversation the id <paramref name="id"/>; null when the program
    /// chooses the id itself.
    /// </summary>
    public static CodingAgent? Beginning(this CodingAgent agent, string id)
    {
        var words = agent.Arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (agent.BeginArguments.Length == 0 || words.Any(word => OwnChoices.Contains(word.Split('=').First())))
        {
            return null;
        }

        return agent.With(agent.BeginArguments, id);
    }

    private static CodingAgent With(this CodingAgent agent, string template, string id)
    {
        // The id comes from another program's files and ends up on a command line.
        if (id.Length == 0 || id.Any(letter => !char.IsAsciiLetterOrDigit(letter) && letter is not ('-' or '_')) || id.StartsWith('-'))
        {
            throw new ArgumentException("This is not a conversation's id: " + id, nameof(id));
        }

        return agent with { Arguments = (agent.Arguments.Trim() + " " + template.Replace(CodingAgent.ConversationPlaceholder, id, StringComparison.Ordinal)).Trim() };
    }
}
