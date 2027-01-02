using System.IO;
using System.Reflection;

namespace Microsoft.VisualStudio.Extensibility.UI;

/// <summary>
/// Reads texts that are part of a library.
/// </summary>
internal static class EmbeddedText
{
    /// <summary>
    /// Reads one, or gives null when there is none of that name.
    /// </summary>
    /// <param name="assembly">The library.</param>
    /// <param name="name">The name.</param>
    public static string Read(Assembly assembly, string name)
    {
        using var file = assembly.GetManifestResourceStream(name);
        if (file is null)
        {
            return null;
        }

        using var reader = new StreamReader(file);

        return reader.ReadToEnd();
    }
}
