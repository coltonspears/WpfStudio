namespace WpfStudio.Core.Agents.History;

/// <summary>
/// Reads the conversations of one agent from where that agent keeps them. None of these places is documented, so a reader
/// leaves out what it doesn't recognise rather than fail.
/// </summary>
internal interface IAgentHistoryReader
{
    /// <summary>
    /// The agent, as <see cref="CodingAgent.Id"/>.
    /// </summary>
    string AgentId { get; }

    /// <summary>
    /// Lists the agent's newest conversations; only those held in <paramref name="scope"/> when it is given.
    /// </summary>
    IReadOnlyList<AgentConversation> List(AgentFolderScope? scope, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the messages of a conversation in order.
    /// </summary>
    IEnumerable<AgentMessage> Read(AgentConversation conversation, CancellationToken cancellationToken = default);
}
