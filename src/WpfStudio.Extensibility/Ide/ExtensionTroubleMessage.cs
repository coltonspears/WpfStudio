namespace WpfStudio.Extensibility.Ide;

/// <summary>
/// Sent when something in an extension failed. The window goes on, and the user can read what happened in the Output pane.
/// </summary>
/// <param name="Owner">The extension's name.</param>
/// <param name="Error">What went wrong.</param>
public sealed record ExtensionTroubleMessage(string Owner, Exception Error);
