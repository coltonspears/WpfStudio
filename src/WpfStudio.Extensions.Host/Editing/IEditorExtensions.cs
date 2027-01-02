namespace WpfStudio.Extensions.Host.Editing;

/// <summary>
/// Lets extensions into editors.
/// </summary>
public interface IEditorExtensions
{
    /// <summary>
    /// An editor shows a file now. Extensions get to see it if there are any that care, or as soon as one asks for it.
    /// </summary>
    /// <param name="site">The editor.</param>
    /// <returns>Ends it, because the editor shows something else now.</returns>
    IDisposable Attach(EditorSite site);
}
