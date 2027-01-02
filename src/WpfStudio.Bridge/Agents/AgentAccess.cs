namespace WpfStudio.Bridge.Agents;

/// <summary>
/// What a tool for coding agents does to the user's work.
/// </summary>
public enum AgentAccess
{
    /// <summary>
    /// It only reads.
    /// </summary>
    Read,

    /// <summary>
    /// It changes files or what the window shows.
    /// </summary>
    Control,

    /// <summary>
    /// It builds, or runs programs of the solution.
    /// </summary>
    Build
}
