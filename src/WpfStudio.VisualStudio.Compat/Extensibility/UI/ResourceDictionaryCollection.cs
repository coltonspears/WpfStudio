using System.Collections;
using System.IO;
using System.Reflection;

namespace Microsoft.VisualStudio.Extensibility.UI;

/// <summary>
/// The texts and styles that a window uses.
/// </summary>
public sealed class ResourceDictionaryCollection : IReadOnlyCollection<string>
{
    private readonly Assembly _assembly;
    private readonly List<string> _dictionaries = [];

    internal ResourceDictionaryCollection(Assembly assembly)
    {
        _assembly = assembly;
    }

    public int Count => _dictionaries.Count;

    /// <summary>
    /// Adds a dictionary of the extension, in the user's language if there is one.
    /// </summary>
    /// <param name="resourceFileName">The name of the embedded file.</param>
    public void AddEmbeddedResource(string resourceFileName)
    {
        var language = System.Globalization.CultureInfo.CurrentUICulture;
        var own = Path.ChangeExtension(resourceFileName, $".{language.Name}.xaml");
        AddXamlString(EmbeddedText.Read(_assembly, own) ?? EmbeddedText.Read(_assembly, resourceFileName) ?? throw new FileNotFoundException($"There is no embedded file {resourceFileName}.", resourceFileName));
    }

    public void AddXamlString(string xaml) => _dictionaries.Add(xaml);

    public IEnumerator<string> GetEnumerator() => _dictionaries.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
