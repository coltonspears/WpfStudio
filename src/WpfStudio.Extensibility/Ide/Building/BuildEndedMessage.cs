namespace WpfStudio.Extensibility.Ide.Building;

/// <summary>
/// Sent when a build has ended.
/// </summary>
/// <param name="Action">What it did.</param>
/// <param name="Project">The project, or null for the whole solution.</param>
/// <param name="Result">How it ended.</param>
public sealed record BuildEndedMessage(BuildAction Action, string? Project, BuildResultKind Result);
