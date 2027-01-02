using WpfStudio.Bridge.Agents;

namespace WpfStudio.Extensibility;

/// <summary>
/// Makes a public method of a part a tool for coding agents. Agents see its parameters with their
/// <see cref="System.ComponentModel.DescriptionAttribute"/>s, and what it returns as JSON, or as it is when it is text.
/// </summary>
/// <param name="name">What agents call it, in lower case with underscores. WpfStudio puts <c>ext_</c> before it.</param>
/// <param name="description">What it does and when to use it, for the model that reads it.</param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AgentToolAttribute(string name, string description) : Attribute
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
    /// What the user must have allowed agents to do before they see it.
    /// </summary>
    public AgentAccess Access { get; set; } = AgentAccess.Read;
}
