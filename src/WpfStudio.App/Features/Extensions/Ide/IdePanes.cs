using WpfStudio.App.Features.Extensions.Contributed;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.App.Features.Extensions.Ide;

/// <summary>
/// The panes of extensions in the window.
/// </summary>
/// <param name="panes">The panes.</param>
public sealed class IdePanes(ExtensionPanesViewModel panes) : IIdePanes
{
    /// <inheritdoc/>
    public void Show(string id) => panes.Show(id);

    /// <inheritdoc/>
    public void Close(string id) => panes.Close(id);

    /// <inheritdoc/>
    public void SetTitle(string id, string title) => panes.For(id, title).Title = title;

    /// <inheritdoc/>
    public void SetToolbar(string id, string place) => panes.SetToolbar(id, place);

    /// <inheritdoc/>
    public bool IsShown(string id) => panes.For(id, id).IsShown;
}
