namespace WpfStudio.Extensions.Host.Packages;

/// <summary>
/// Remembers on disk which extensions are starting. Whoever is still in it at the next start took the whole program down.
/// </summary>
public interface IStartRecord
{
    /// <summary>
    /// The extensions during whose start the program ended the last time.
    /// </summary>
    IReadOnlyList<string> Crashed { get; }

    /// <summary>
    /// Reads who didn't get through the last start, and begins anew.
    /// </summary>
    void Open();

    /// <summary>
    /// Writes down that an extension starts, or that it brought the program down.
    /// </summary>
    /// <param name="extension">The extension's id.</param>
    void Begin(string extension);

    /// <summary>
    /// Takes an extension off again, because it runs or failed without harm to the rest.
    /// </summary>
    /// <param name="extension">The extension's id.</param>
    void End(string extension);

    /// <summary>
    /// Forgets who is still starting, because the user closes the window. That is no one's fault.
    /// </summary>
    void Close();
}
