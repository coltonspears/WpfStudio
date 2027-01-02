using System.Collections.ObjectModel;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Formatting;

namespace WpfStudio.Extensions.Host.Editing.Formats;

/// <summary>
/// The looks of classified text.
/// </summary>
internal sealed class ClassificationFormatMap : IClassificationFormatMap
{
    private static readonly TextFormattingRunProperties s_nothing = TextFormattingRunProperties.CreateTextFormattingRunProperties();
    private readonly IEditorFormatMap _formats;
    private readonly IReadOnlyDictionary<string, string> _keys;
    private readonly List<IClassificationType> _order;
    private readonly Dictionary<IClassificationType, TextFormattingRunProperties> _set = [];
    private readonly Dictionary<IClassificationType, TextFormattingRunProperties> _own = [];
    private bool _hasChanged;

    /// <summary>
    /// Makes the looks.
    /// </summary>
    /// <param name="formats">Everything that has a look, by name.</param>
    /// <param name="keys">The name of the look for each classification that has one with a name of its own.</param>
    /// <param name="order">The classifications, from those that others cover to those that cover others.</param>
    public ClassificationFormatMap(IEditorFormatMap formats, IReadOnlyDictionary<string, string> keys, IEnumerable<IClassificationType> order)
    {
        _formats = formats;
        _keys = keys;
        _order = [.. order.Distinct()];
        formats.FormatMappingChanged += (_, _) => Tell();
    }

    /// <inheritdoc/>
    public event EventHandler<EventArgs>? ClassificationFormatMappingChanged;

    /// <inheritdoc/>
    public ReadOnlyCollection<IClassificationType> CurrentPriorityOrder => new([.. _order]);

    /// <inheritdoc/>
    public TextFormattingRunProperties DefaultTextProperties
    {
        get;
        set
        {
            if (!field.Equals(value))
            {
                field = value;
                Tell();
            }
        }
    }
    = s_nothing;

    /// <inheritdoc/>
    public bool IsInBatchUpdate { get; private set; }

    /// <summary>
    /// What a classification and those it is based on say about the look, without the look of plain text.
    /// </summary>
    /// <param name="classificationType">The classification.</param>
    public TextFormattingRunProperties GetOwnProperties(IClassificationType classificationType)
    {
        if (!_own.TryGetValue(classificationType, out var look))
        {
            look = s_nothing;
            foreach (var basis in classificationType.BaseTypes.OrderBy(PlaceOf))
            {
                look = GetOwnProperties(basis).Over(look);
            }

            look = GetExplicitTextProperties(classificationType).Over(look);
            _own.Add(classificationType, look);
        }

        return look;
    }

    /// <summary>
    /// Where a classification stands between those that others cover and those that cover others.
    /// </summary>
    /// <param name="classificationType">The classification.</param>
    public int PlaceOf(IClassificationType classificationType) => _order.IndexOf(classificationType);

    /// <inheritdoc/>
    public TextFormattingRunProperties GetTextProperties(IClassificationType classificationType) => GetOwnProperties(classificationType).Over(DefaultTextProperties);

    /// <inheritdoc/>
    public TextFormattingRunProperties GetExplicitTextProperties(IClassificationType classificationType) =>
        _set.TryGetValue(classificationType, out var look) ? look : FormatReader.Read(_formats.GetProperties(GetEditorFormatMapKey(classificationType)));

    /// <inheritdoc/>
    public string GetEditorFormatMapKey(IClassificationType classificationType) => _keys.GetValueOrDefault(classificationType.Classification, classificationType.Classification);

    /// <inheritdoc/>
    public void AddExplicitTextProperties(IClassificationType classificationType, TextFormattingRunProperties properties)
    {
        if (!_order.Contains(classificationType))
        {
            _order.Add(classificationType);
        }

        SetExplicitTextProperties(classificationType, properties);
    }

    /// <inheritdoc/>
    public void AddExplicitTextProperties(IClassificationType classificationType, TextFormattingRunProperties properties, IClassificationType priority)
    {
        _order.Remove(classificationType);
        _order.Insert(Math.Max(0, _order.IndexOf(priority)), classificationType);
        SetExplicitTextProperties(classificationType, properties);
    }

    /// <inheritdoc/>
    public void SetTextProperties(IClassificationType classificationType, TextFormattingRunProperties properties) => SetExplicitTextProperties(classificationType, properties);

    /// <inheritdoc/>
    public void SetExplicitTextProperties(IClassificationType classificationType, TextFormattingRunProperties properties)
    {
        _set[classificationType] = properties;
        Tell();
    }

    /// <inheritdoc/>
    public void SwapPriorities(IClassificationType firstType, IClassificationType secondType)
    {
        var first = _order.IndexOf(firstType);
        var second = _order.IndexOf(secondType);
        if (first < 0 || second < 0)
        {
            return;
        }

        (_order[first], _order[second]) = (_order[second], _order[first]);
        Tell();
    }

    /// <inheritdoc/>
    public void BeginBatchUpdate() => IsInBatchUpdate = true;

    /// <inheritdoc/>
    public void EndBatchUpdate()
    {
        IsInBatchUpdate = false;
        if (_hasChanged)
        {
            Tell();
        }
    }

    private void Tell()
    {
        _own.Clear();
        _hasChanged = IsInBatchUpdate;
        if (!IsInBatchUpdate)
        {
            ClassificationFormatMappingChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
