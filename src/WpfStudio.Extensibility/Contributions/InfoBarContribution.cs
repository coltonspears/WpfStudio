namespace WpfStudio.Extensibility.Contributions;

/// <summary>
/// A message across the top of the window that stays until it is closed.
/// </summary>
/// <param name="Text">The message.</param>
/// <param name="Kind">How serious it is.</param>
/// <param name="Owner">The name of the extension it comes from.</param>
public sealed record InfoBarContribution(string Text, InfoBarKind Kind, string Owner)
{
    /// <summary>
    /// What the user can do about it.
    /// </summary>
    public IReadOnlyList<InfoBarAction> Actions { get; init; } = [];

    /// <summary>
    /// Called once when the user closes the bar.
    /// </summary>
    public Action? Closed { get; init; }
}
