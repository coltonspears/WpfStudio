using WpfStudio.Extensions.Installed;

namespace WpfStudio.Extensions.Host.Loading;

/// <summary>
/// The libraries of every extension that runs.
/// </summary>
public interface IExtensionAssemblies
{
    /// <summary>
    /// Prepares to load an extension's libraries. Nothing is loaded yet.
    /// </summary>
    /// <param name="extension">What the extension contains.</param>
    /// <param name="folder">The folder it is unpacked in.</param>
    /// <returns>The context that its libraries load in.</returns>
    ExtensionLoadContext Add(ExtensionIndex extension, string folder);
}
