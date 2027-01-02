namespace WpfStudio.Extensions.Host.Editing.Sessions;

/// <summary>
/// An editor of the window, with what extensions have to do with it once they do.
/// </summary>
/// <param name="site">The editor.</param>
/// <param name="end">Takes it off the list.</param>
internal sealed class OpenEditor(EditorSite site, Action<OpenEditor> end) : IDisposable
{
    /// <summary>
    /// The editor.
    /// </summary>
    public EditorSite Site => site;

    /// <summary>
    /// What extensions have to do with it. Null until they do.
    /// </summary>
    public ViewSession? Session { get; set; }

    /// <inheritdoc/>
    public void Dispose()
    {
        end(this);
        Session?.Dispose();
        Session = null;
    }
}
