namespace WpfStudio.Extensions.Translation;

/// <summary>
/// How the panes of extensions are named in a window layout.
/// </summary>
public static class PaneIds
{
    private const string Prefix = Extensibility.PaneIds.Prefix;

    /// <summary>
    /// The id of a tool window.
    /// </summary>
    public static string Of(Guid toolWindow, int instance = 0) => instance == 0 ? $"{Prefix}{toolWindow:D}" : $"{Prefix}{toolWindow:D}:{instance}";

    /// <summary>
    /// Whether an id in a saved layout names an extension's pane, installed or not.
    /// </summary>
    public static bool IsOfExtension(string? id) => id is not null && id.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);
}
