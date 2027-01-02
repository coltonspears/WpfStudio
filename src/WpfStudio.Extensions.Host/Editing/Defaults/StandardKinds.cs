using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Utilities;
using Microsoft.VisualStudio.Utilities.Implementation;
using WpfStudio.Extensions.Host.Contexts;

namespace WpfStudio.Extensions.Host.Editing.Defaults;

/// <summary>
/// Tells the editor the kinds of text that extensions expect to be there.
/// </summary>
/// <param name="others">The kinds that extensions and the editor itself define.</param>
[Export(typeof(IContentTypeDefinitionSource))]
[method: ImportingConstructor]
internal sealed class StandardKinds([ImportMany] IEnumerable<Lazy<ContentTypeDefinition, IContentTypeDefinitionMetadata>> others) : IContentTypeDefinitionSource
{
    private const string Code = "code";

    /// <inheritdoc/>
    public IEnumerable<IContentTypeDefinition> Definitions => [.. ContentKinds.Languages.Select(kind => new Definition(kind.Name, [kind.Base])), .. FindMissing()];

    // Extensions base their kinds on some that only Visual Studio has. Without a place below "code", nothing for code would reach them.
    private IEnumerable<Definition> FindMissing()
    {
        var known = ContentKinds.Languages
            .Select(kind => kind.Name)
            .Concat(others.Select(other => other.Metadata.Name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return others
            .SelectMany(other => other.Metadata.BaseDefinition ?? [])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(name => !known.Contains(name))
            .Select(name => new Definition(name, [Code]));
    }

    private sealed record Definition(string Name, IEnumerable<string> BaseDefinitions) : IContentTypeDefinition;
}
