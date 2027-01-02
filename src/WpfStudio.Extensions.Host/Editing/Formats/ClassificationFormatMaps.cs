using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Host.Editing.Defaults;

namespace WpfStudio.Extensions.Host.Editing.Formats;

/// <summary>
/// Hands out the looks of classified text.
/// </summary>
[Export(typeof(IClassificationFormatMapService))]
internal sealed class ClassificationFormatMaps : IClassificationFormatMapService
{
    private readonly Dictionary<string, ClassificationFormatMap> _maps = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _keys = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<IClassificationType> _order = [];
    private readonly IEditorFormatMapService _formats;

    /// <summary>
    /// Collects the looks that there are.
    /// </summary>
    /// <param name="definitions">The looks that extensions bring along.</param>
    /// <param name="formats">Everything that has a look.</param>
    /// <param name="types">The classifications.</param>
    [ImportingConstructor]
    public ClassificationFormatMaps(
        [ImportMany] IEnumerable<Lazy<EditorFormatDefinition, IClassificationFormatMetadata>> definitions,
        IEditorFormatMapService formats,
        IClassificationTypeRegistryService types)
    {
        _formats = formats;
        _order.AddRange(StandardClassifications.Formats.Select(format => types.GetClassificationType(format.Name)).OfType<IClassificationType>());
        foreach (var definition in Orderer.Order(definitions))
        {
            foreach (var name in definition.Metadata.ClassificationTypeNames)
            {
                _keys[name] = ((IOrderable)definition.Metadata).Name;
                if (types.GetClassificationType(name) is { } type)
                {
                    _order.Add(type);
                }
            }
        }
    }

    /// <inheritdoc/>
    public IClassificationFormatMap GetClassificationFormatMap(ITextView textView) => GetClassificationFormatMap(EditorFormatMaps.Text);

    /// <inheritdoc/>
    public IClassificationFormatMap GetClassificationFormatMap(string category)
    {
        if (!_maps.TryGetValue(category, out var map))
        {
            map = new ClassificationFormatMap(_formats.GetEditorFormatMap(category), _keys, _order);
            _maps.Add(category, map);
        }

        return map;
    }
}
