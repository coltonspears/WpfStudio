using System.Windows;
using Microsoft.VisualStudio.Text.Classification;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Host.Editing.Formats;

/// <summary>
/// The looks of what is in an editor, by name.
/// </summary>
/// <param name="definitions">The looks that extensions bring along.</param>
/// <param name="theme">WpfStudio's theme, which has the others.</param>
internal sealed class EditorFormatMap(IReadOnlyDictionary<string, Lazy<EditorFormatDefinition, IEditorFormatMetadata>> definitions, IIdeTheme theme) : IEditorFormatMap2
{
    private readonly Dictionary<string, ResourceDictionary> _set = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ResourceDictionary> _made = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _changed = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public event EventHandler<FormatItemsEventArgs>? FormatMappingChanged;

    /// <inheritdoc/>
    public bool IsInBatchUpdate { get; private set; }

    /// <inheritdoc/>
    public ResourceDictionary GetProperties(string key)
    {
        if (_set.TryGetValue(key, out var properties) || _made.TryGetValue(key, out properties))
        {
            return properties;
        }

        properties = definitions.TryGetValue(key, out var definition) ? definition.Value.CreateResourceDictionary() : ThemeFormats.Create(key, theme);
        _made.Add(key, properties);

        return properties;
    }

    /// <inheritdoc/>
    public void AddProperties(string key, ResourceDictionary properties)
    {
        if (GetProperties(key).Count == 0)
        {
            SetProperties(key, properties);
        }
    }

    /// <inheritdoc/>
    public void SetProperties(string key, ResourceDictionary properties)
    {
        _set[key] = properties;
        Tell([key]);
    }

    /// <inheritdoc/>
    public void ClearProperties()
    {
        var keys = _set.Keys.ToList();
        _set.Clear();
        Tell(keys);
    }

    /// <inheritdoc/>
    public void ClearProperties(string key)
    {
        if (_set.Remove(key))
        {
            Tell([key]);
        }
    }

    /// <inheritdoc/>
    public void BeginBatchUpdate() => IsInBatchUpdate = true;

    /// <inheritdoc/>
    public void EndBatchUpdate()
    {
        IsInBatchUpdate = false;
        var keys = _changed.ToList();
        _changed.Clear();
        Tell(keys);
    }

    /// <summary>
    /// Takes the colours from the theme again.
    /// </summary>
    public void Refresh()
    {
        var keys = _made.Keys.ToList();
        _made.Clear();
        Tell(keys);
    }

    private void Tell(IReadOnlyList<string> keys)
    {
        if (IsInBatchUpdate)
        {
            _changed.UnionWith(keys);
        }
        else if (keys.Count > 0)
        {
            FormatMappingChanged?.Invoke(this, new FormatItemsEventArgs(new([.. keys])));
        }
    }
}
