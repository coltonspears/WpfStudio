namespace WpfStudio.Extensibility.Ide.Building;

/// <summary>
/// Sent when a build starts.
/// </summary>
/// <param name="Action">What it does.</param>
/// <param name="Project">The project, or null for the whole solution.</param>
public sealed record BuildStartedMessage(BuildAction Action, string? Project);
