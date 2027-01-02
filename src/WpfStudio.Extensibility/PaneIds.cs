using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensibility;

/// <summary>
/// Finds the panes that an extension added by their views.
/// </summary>
public static class PaneIds
{
    /// <summary>
    /// What the ids of all panes of extensions begin with. The window knows them by it, even before the extension is there.
    /// </summary>
    public const string Prefix = "Extension:";

    /// <summary>
    /// The id of the pane with a view.
    /// </summary>
    /// <typeparam name="TView">The view.</typeparam>
    public static string Of<TView>() => Prefix + typeof(TView).FullName;

    /// <summary>
    /// Opens the pane with a view, or brings it to the front.
    /// </summary>
    /// <typeparam name="TView">The view.</typeparam>
    /// <param name="panes">The panes.</param>
    public static void Show<TView>(this IIdePanes panes) => panes.Show(Of<TView>());
}
