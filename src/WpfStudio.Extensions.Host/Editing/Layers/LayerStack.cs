using System.Windows.Controls;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Rendering;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Layers;

/// <summary>
/// The sheets of an editor in their order, made when they are first asked for.
/// </summary>
internal sealed class LayerStack : IDisposable
{
    private readonly EditorView _view;
    private readonly List<string> _order;
    private readonly Dictionary<string, AdornmentLayer> _layers = [];
    private readonly Dictionary<KnownLayer, Grid> _gaps = [];
    private readonly TranslateTransform _scrolling = new();

    /// <summary>
    /// Puts the sheets in order.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="definitions">All sheets that there are.</param>
    public LayerStack(EditorView view, IEnumerable<Lazy<AdornmentLayerDefinition, IOrderable>> definitions)
    {
        _view = view;
        _order = [.. Orderer.Order(definitions).Select(definition => definition.Metadata.Name)];
        Scroll();
    }

    /// <summary>
    /// Finds a sheet, or makes it.
    /// </summary>
    /// <param name="name">Its name.</param>
    public AdornmentLayer Get(string name)
    {
        if (_layers.TryGetValue(name, out var layer))
        {
            return layer;
        }

        var rank = _order.IndexOf(name);
        if (rank < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(name), name, "No extension defines this adornment layer.");
        }

        layer = new AdornmentLayer(_view, _scrolling);
        _layers.Add(name, layer);
        var gap = GapOf(rank);
        gap.Children.Insert(gap.Children.OfType<AdornmentLayer>().Count(other => _order.IndexOf(NameOf(other)) < rank), layer);

        return layer;
    }

    /// <summary>
    /// Moves everything to where the text is now.
    /// </summary>
    public void Scroll()
    {
        _scrolling.X = -_view.ViewportLeft;
        _scrolling.Y = -_view.ViewportTop;
    }

    /// <summary>
    /// Keeps what is on the sheets with the text.
    /// </summary>
    /// <param name="change">The new layout.</param>
    public void Follow(TextViewLayoutChangedEventArgs change)
    {
        Scroll();
        foreach (var layer in _layers.Values)
        {
            layer.Follow(change);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var gap in _gaps.Values)
        {
            _view.Area.TextView.Layers.Remove(gap);
        }
    }

    private string NameOf(AdornmentLayer layer) => _layers.First(pair => ReferenceEquals(pair.Value, layer)).Key;

    // The editor draws its background, the selection, the text and the caret itself. The sheets lie between them.
    private Grid GapOf(int rank)
    {
        var below = rank > RankOf(PredefinedAdornmentLayers.Caret) ? KnownLayer.Caret
            : rank > RankOf(PredefinedAdornmentLayers.Text) ? KnownLayer.Text
            : rank > RankOf(PredefinedAdornmentLayers.Selection) ? KnownLayer.Selection
            : KnownLayer.Background;
        if (!_gaps.TryGetValue(below, out var gap))
        {
            gap = new Grid();
            _gaps.Add(below, gap);
            _view.Area.TextView.InsertLayer(gap, below, LayerInsertionPosition.Above);
        }

        return gap;
    }

    private int RankOf(string name) => _order.IndexOf(name);
}
