using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Formatting;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Layers;

/// <summary>
/// A sheet over or under the text on which extensions draw. Its places count from the beginning of the text.
/// </summary>
internal sealed class AdornmentLayer : Canvas, IAdornmentLayer
{
    private readonly EditorView _view;
    private readonly List<AdornmentElement> _elements = [];

    /// <summary>
    /// Makes an empty sheet.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="scrolling">Moves everything as the text scrolls.</param>
    public AdornmentLayer(EditorView view, Transform scrolling)
    {
        _view = view;
        RenderTransform = scrolling;
    }

    /// <inheritdoc/>
    public IWpfTextView TextView => _view;

    /// <inheritdoc/>
    public bool IsEmpty => _elements.Count == 0;

    /// <inheritdoc/>
    public ReadOnlyCollection<IAdornmentLayerElement> Elements => new([.. _elements]);

    /// <inheritdoc/>
    public bool AddAdornment(SnapshotSpan visualSpan, object? tag, UIElement adornment) =>
        AddAdornment(AdornmentPositioningBehavior.TextRelative, visualSpan, tag, adornment, removedCallback: null);

    /// <inheritdoc/>
    public bool AddAdornment(AdornmentPositioningBehavior behavior, SnapshotSpan? visualSpan, object? tag, UIElement adornment, AdornmentRemovedCallback? removedCallback)
    {
        if (behavior == AdornmentPositioningBehavior.TextRelative && visualSpan is null)
        {
            throw new ArgumentNullException(nameof(visualSpan), "What moves with the text has to belong to some.");
        }

        if (visualSpan is { } span && !_view.TextViewLines.IntersectsBufferSpan(span.TranslateTo(_view.TextSnapshot, SpanTrackingMode.EdgeInclusive)))
        {
            return false;
        }

        // WPF refuses what is already somewhere else, and then it must not count as being here.
        Children.Add(adornment);
        _elements.Add(new AdornmentElement(visualSpan, behavior, tag, adornment, removedCallback));

        return true;
    }

    /// <inheritdoc/>
    public void RemoveAdornment(UIElement adornment) => RemoveMatchingAdornments(element => ReferenceEquals(element.Adornment, adornment));

    /// <inheritdoc/>
    public void RemoveAdornmentsByTag(object tag) => RemoveMatchingAdornments(element => Equals(element.Tag, tag));

    /// <inheritdoc/>
    public void RemoveAdornmentsByVisualSpan(SnapshotSpan visualSpan) => RemoveMatchingAdornments(visualSpan, _ => true);

    /// <inheritdoc/>
    public void RemoveAllAdornments() => RemoveMatchingAdornments(_ => true);

    /// <inheritdoc/>
    public void RemoveMatchingAdornments(SnapshotSpan visualSpan, Predicate<IAdornmentLayerElement> match) =>
        RemoveMatchingAdornments(element => element.VisualSpan is { } span && visualSpan.TranslateTo(span.Snapshot, SpanTrackingMode.EdgeInclusive).IntersectsWith(span) && match(element));

    /// <inheritdoc/>
    public void RemoveMatchingAdornments(Predicate<IAdornmentLayerElement> match)
    {
        foreach (var element in _elements.Where(element => match(element)).ToList())
        {
            _elements.Remove(element);
            Children.Remove(element.Adornment);
            element.RemovedCallback?.Invoke(element.Tag, element.Adornment);
        }
    }

    /// <summary>
    /// Keeps what belongs to a text with it, and takes away what belongs to lines that are gone or laid out anew.
    /// </summary>
    /// <param name="change">The new layout.</param>
    public void Follow(TextViewLayoutChangedEventArgs change)
    {
        if (_elements.Count == 0)
        {
            return;
        }

        foreach (var element in _elements)
        {
            element.MoveTo(change.NewSnapshot);
        }

        RemoveMatchingAdornments(element => element.Behavior == AdornmentPositioningBehavior.TextRelative && !IsStillThere(element));
        var right = change.NewViewState.ViewportLeft - change.OldViewState.ViewportLeft;
        var down = change.NewViewState.ViewportTop - change.OldViewState.ViewportTop;
        foreach (var element in _elements)
        {
            switch (element.Behavior)
            {
                case AdornmentPositioningBehavior.TextRelative when LinesOf(element).FirstOrDefault() is { Change: TextViewLineChange.Translated } line:
                    Move(element.Adornment, 0, line.DeltaY);
                    break;
                case AdornmentPositioningBehavior.ViewportRelative:
                    Move(element.Adornment, right, down);
                    break;
            }
        }
    }

    private static void Move(UIElement element, double right, double down)
    {
        if (right != 0)
        {
            SetLeft(element, Origin(GetLeft(element)) + right);
        }

        if (down != 0)
        {
            SetTop(element, Origin(GetTop(element)) + down);
        }
    }

    private static double Origin(double place) => double.IsNaN(place) ? 0 : place;

    private Collection<ITextViewLine> LinesOf(IAdornmentLayerElement element) =>
        element.VisualSpan is { } span ? _view.TextViewLines.GetTextViewLinesIntersectingSpan(span) : [];

    private bool IsStillThere(IAdornmentLayerElement element) => LinesOf(element) is { Count: > 0 } lines && lines.All(line => line.Change != TextViewLineChange.NewOrReformatted);
}
