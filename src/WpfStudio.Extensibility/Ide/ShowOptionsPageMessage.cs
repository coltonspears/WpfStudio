namespace WpfStudio.Extensibility.Ide;

/// <summary>
/// Sent when an extension wants the user to see a page of its settings.
/// </summary>
/// <param name="PageId">The page's id.</param>
public sealed record ShowOptionsPageMessage(string PageId);
