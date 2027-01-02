namespace WpfStudio.Bridge.Agents;

/// <summary>
/// A tool for coding agents.
/// </summary>
/// <param name="name">What agents call it, in lower case with underscores. WpfStudio puts <c>ext_</c> before it.</param>
/// <param name="description">What it does and when to use it, for the model that reads it.</param>
/// <param name="method">
/// Does the work, on a background thread. Agents see its parameters with their <see cref="System.ComponentModel.DescriptionAttribute"/>s,
/// except for a <see cref="CancellationToken"/>. What it returns is sent as JSON, or as it is when it is text.
/// </param>
public sealed class AgentTool(string name, string description, Delegate method)
{
    /// <summary>
    /// What agents call it.
    /// </summary>
    public string Name { get; } = name;

    /// <summary>
    /// What it does and when to use it.
    /// </summary>
    public string Description { get; } = description;

    /// <summary>
    /// Does the work.
    /// </summary>
    public Delegate Method { get; } = method;

    /// <summary>
    /// What the user must have allowed agents to do before they see it.
    /// </summary>
    public AgentAccess Access { get; set; } = AgentAccess.Read;
}
