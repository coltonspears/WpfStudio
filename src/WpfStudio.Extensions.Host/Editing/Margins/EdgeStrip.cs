using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualStudio.Text.Editor;

namespace WpfStudio.Extensions.Host.Editing.Margins;

/// <summary>
/// One edge of an editor with what extensions put there.
/// </summary>
internal sealed class EdgeStrip : StackPanel, IWpfTextViewMargin
{
    private readonly Dictionary<string, IWpfTextViewMargin> _margins = [];

    /// <summary>
    /// Makes an empty strip.
    /// </summary>
    /// <param name="name">The name of the edge.</param>
    public EdgeStrip(string name)
    {
        Edge = name;
        Orientation = name is PredefinedMarginNames.Left or PredefinedMarginNames.Right ? Orientation.Horizontal : Orientation.Vertical;
    }

    /// <summary>
    /// The name of the edge.
    /// </summary>
    public string Edge { get; }

    /// <inheritdoc/>
    public FrameworkElement VisualElement => this;

    /// <inheritdoc/>
    public double MarginSize => Orientation == Orientation.Horizontal ? ActualWidth : ActualHeight;

    /// <inheritdoc/>
    public bool Enabled => true;

    /// <summary>
    /// The edge that a name stands for. Visual Studio has strips within strips. WpfStudio has one on each side.
    /// </summary>
    /// <param name="container">The name of Visual Studio's strip.</param>
    public static string EdgeOf(string container) => container switch
    {
        PredefinedMarginNames.Top                                                                   => PredefinedMarginNames.Top,
        PredefinedMarginNames.Left or PredefinedMarginNames.LeftSelection                           => PredefinedMarginNames.Left,
        PredefinedMarginNames.Right or PredefinedMarginNames.RightControl                           => PredefinedMarginNames.Right,
        PredefinedMarginNames.VerticalScrollBarContainer or PredefinedMarginNames.VerticalScrollBar => PredefinedMarginNames.Right,
        _                                                                                           => PredefinedMarginNames.Bottom
    };

    /// <summary>
    /// Adds something at the far end.
    /// </summary>
    /// <param name="name">Its name.</param>
    /// <param name="margin">What it is.</param>
    public void Add(string name, IWpfTextViewMargin margin)
    {
        _margins[name] = margin;
        Children.Add(margin.VisualElement);
    }

    /// <inheritdoc/>
    public ITextViewMargin? GetTextViewMargin(string marginName)
    {
        if (marginName == Edge)
        {
            return this;
        }

        return _margins.TryGetValue(marginName, out var margin) ? margin : _margins.Values.Select(inner => inner.GetTextViewMargin(marginName)).FirstOrDefault(found => found is not null);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var margin in _margins.Values)
        {
            margin.Dispose();
        }

        _margins.Clear();
        Children.Clear();
    }
}
