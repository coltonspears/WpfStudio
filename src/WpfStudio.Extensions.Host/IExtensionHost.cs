using WpfStudio.Extensions.Installed;

namespace WpfStudio.Extensions.Host;

/// <summary>
/// Runs extensions inside WpfStudio.
/// </summary>
public interface IExtensionHost
{
    /// <summary>
    /// Connects the stand-ins for Visual Studio with the window. It must be called on the UI thread, before anything starts.
    /// </summary>
    void Prepare();

    /// <summary>
    /// Adds an extension to the window. Its code loads when something of it is first needed, or when a state that it waits for comes.
    /// </summary>
    /// <param name="extension">What the extension contains.</param>
    /// <param name="folder">The folder it is unpacked in.</param>
    void Add(ExtensionIndex extension, string folder);

    /// <summary>
    /// Starts what waits for a state or an editor, now that all extensions that were installed before have been added. Those that are
    /// added afterwards start at once.
    /// </summary>
    void Begin();

    /// <summary>
    /// Finds the extension whose code an error comes from.
    /// </summary>
    /// <param name="error">The error.</param>
    /// <returns>The extension's id, or null when no extension had a part in it.</returns>
    string? OwnerOf(Exception error);

    /// <summary>
    /// Tells every package that the window closes.
    /// </summary>
    void Stop();
}
