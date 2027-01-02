namespace WpfStudio.Extensibility.Ide.Workspace;

/// <summary>
/// Sent after a solution was opened or closed, or after its projects or their files changed.
/// </summary>
/// <param name="Before">The solution as it was, or null.</param>
/// <param name="After">The solution as it is, or null.</param>
public sealed record SolutionChangedMessage(IdeSolution? Before, IdeSolution? After);
