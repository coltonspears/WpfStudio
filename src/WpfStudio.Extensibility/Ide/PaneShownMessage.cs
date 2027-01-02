namespace WpfStudio.Extensibility.Ide;

/// <summary>
/// Sent when the content of an extension's pane comes into view or goes out of it.
/// </summary>
/// <param name="Id">The pane's id.</param>
/// <param name="IsShown">Whether it can be seen now.</param>
public sealed record PaneShownMessage(string Id, bool IsShown);
