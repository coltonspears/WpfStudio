using System.Reflection;

namespace WpfStudio.Extensions.Host.Loading;

/// <summary>
/// Answers requests for Visual Studio's assemblies.
/// </summary>
public interface IStandInAssemblies
{
    /// <summary>
    /// Finds the assembly that stands in for one of Visual Studio's.
    /// </summary>
    /// <param name="name">The name that an extension asks for.</param>
    /// <returns>The assembly, or null when the name isn't one of Visual Studio's.</returns>
    Assembly? Find(string name);

    /// <summary>
    /// Makes those of Visual Studio's assemblies again that an extension uses more of than WpfStudio has. They get a type without
    /// any function in the place of each that is missing.
    /// </summary>
    /// <param name="libraries">The files of the extension's libraries.</param>
    /// <returns>The assemblies' files by their names. Empty when nothing is missing.</returns>
    IReadOnlyDictionary<string, byte[]> FillUp(IEnumerable<string> libraries);
}
