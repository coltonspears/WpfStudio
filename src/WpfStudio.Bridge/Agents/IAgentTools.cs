namespace WpfStudio.Bridge.Agents;

/// <summary>
/// Tools that coding agents can use through WpfStudio's own server. The user turns that server on in Settings, under Agents.
/// </summary>
public interface IAgentTools : IStudioFeature
{
    /// <summary>
    /// Offers a tool. Agents that are connected already see it after they connect again.
    /// </summary>
    /// <param name="tool">The tool.</param>
    /// <returns>Takes the tool away again when disposed.</returns>
    /// <exception cref="ArgumentException">Another tool of an extension has that name.</exception>
    IDisposable Add(AgentTool tool);
}
