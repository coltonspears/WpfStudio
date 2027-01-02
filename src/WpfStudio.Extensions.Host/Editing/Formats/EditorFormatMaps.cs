using System.ComponentModel.Composition;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Host.Editing.Formats;

/// <summary>
/// Hands out the looks of what is in editors.
/// </summary>
[Export(typeof(IEditorFormatMapService))]
internal sealed class EditorFormatMaps : IEditorFormatMapService
{
    /// <summary>
    /// The name of the looks for editors of files.
    /// </summary>
    public const string Text = "text";

    private readonly Dictionary<string, EditorFormatMap> _maps = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Lazy<EditorFormatDefinition, IEditorFormatMetadata>> _definitions = new(StringComparer.OrdinalIgnoreCase);
    private readonly IIdeTheme _theme;

    /// <summary>
    /// Collects the looks that there are.
    /// </summary>
    /// <param name="definitions">The looks that extensions bring along.</param>
    /// <param name="theme">WpfStudio's theme.</param>
    [ImportingConstructor]
    public EditorFormatMaps([ImportMany] IEnumerable<Lazy<EditorFormatDefinition, IEditorFormatMetadata>> definitions, IIdeTheme theme)
    {
        _theme = theme;
        foreach (var definition in definitions.OrderBy(definition => definition.Metadata.Priority))
        {
            _definitions[definition.Metadata.Name] = definition;
        }

        VSColorTheme.ThemeChanged += OnThemeChanged;
    }

    /// <inheritdoc/>
    public IEditorFormatMap GetEditorFormatMap(ITextView view) => GetEditorFormatMap(Text);

    /// <inheritdoc/>
    public IEditorFormatMap GetEditorFormatMap(string category)
    {
        if (!_maps.TryGetValue(category, out var map))
        {
            map = new EditorFormatMap(_definitions, _theme);
            _maps.Add(category, map);
        }

        return map;
    }

    private void OnThemeChanged(ThemeChangedEventArgs e)
    {
        foreach (var map in _maps.Values)
        {
            map.Refresh();
        }
    }
}
