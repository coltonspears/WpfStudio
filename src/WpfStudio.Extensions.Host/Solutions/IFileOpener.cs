using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// Opens files in the editor.
/// </summary>
internal interface IFileOpener
{
    /// <summary>
    /// Opens a file, or finds its tab.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>Its window. Null when the file can't be opened as text.</returns>
    IVsWindowFrame? Open(string path);

    /// <summary>
    /// The number of an open file in the running document table. 0 when it isn't open.
    /// </summary>
    /// <param name="path">The file.</param>
    uint CookieOf(string path);
}
