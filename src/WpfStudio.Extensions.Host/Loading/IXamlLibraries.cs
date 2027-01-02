using System.Reflection;

namespace WpfStudio.Extensions.Host.Loading;

/// <summary>
/// The libraries with XAML that several extensions bring.
/// </summary>
public interface IXamlLibraries
{
    /// <summary>
    /// Finds the one copy of a library that all extensions use.
    /// </summary>
    /// <param name="name">The library's name.</param>
    /// <param name="asker">The extension that needs it.</param>
    /// <returns>The library, or null when the extension uses its own copy.</returns>
    Assembly? Find(string name, ExtensionLoadContext asker);
}
