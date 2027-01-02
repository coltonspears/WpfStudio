namespace WpfStudio.App.Features.Extensions.Messages;

/// <summary>
/// Puts a pane away. Its content stays for the next time it is shown.
/// </summary>
/// <param name="PaneId">The pane's id in the layout.</param>
public sealed record ClosePaneMessage(string PaneId);
