using System.Windows;
using System.Windows.Controls;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Tagging;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Tags;

/// <summary>
/// Makes room in the lines for what extensions put between the letters, or in place of some.
/// </summary>
internal sealed class InTextGenerator : VisualLineElementGenerator, IDisposable
{
    private readonly EditorView _view;
    private readonly ITagAggregator<IntraTextAdornmentTag> _elements;
    private readonly ITagAggregator<SpaceNegotiatingAdornmentTag> _gaps;
    private readonly Dictionary<UIElement, AdornmentRemovedCallback> _shown = [];
    private List<Insertion> _line = [];

    /// <summary>
    /// Begins to make room.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="parts">Has the tags.</param>
    public InTextGenerator(EditorView view, ViewParts parts)
    {
        _view = view;
        _elements = parts.Tags.CreateTagAggregator<IntraTextAdornmentTag>(view);
        _gaps = parts.Tags.CreateTagAggregator<SpaceNegotiatingAdornmentTag>(view);
        _elements.BatchedTagsChanged += OnTagsChanged;
        _gaps.BatchedTagsChanged += OnTagsChanged;
        view.LayoutChanged += OnLayoutChanged;

        // Folded text stays folded, so this comes after everything that is there already.
        view.Area.TextView.ElementGenerators.Add(this);
    }

    /// <inheritdoc/>
    public override void StartGeneration(ITextRunConstructionContext context)
    {
        base.StartGeneration(context);
        _line = _view.TryDraw() ? Find(context.VisualLine.FirstDocumentLine) : [];
    }

    /// <inheritdoc/>
    public override int GetFirstInterestedOffset(int startOffset)
    {
        foreach (var insertion in _line)
        {
            if (insertion.Offset >= startOffset)
            {
                return insertion.Offset;
            }
        }

        return -1;
    }

    /// <inheritdoc/>
    public override VisualLineElement? ConstructElement(int offset)
    {
        var index = _line.FindIndex(insertion => insertion.Offset == offset);
        if (index < 0)
        {
            return null;
        }

        var insertion = _line[index];
        _line.RemoveAt(index);

        return insertion.Make();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _view.Area.TextView.ElementGenerators.Remove(this);
        _view.LayoutChanged -= OnLayoutChanged;
        _elements.BatchedTagsChanged -= OnTagsChanged;
        _gaps.BatchedTagsChanged -= OnTagsChanged;
        _elements.Dispose();
        _gaps.Dispose();
    }

    private static void Free(UIElement element)
    {
        // The same element comes again when its line is laid out anew, perhaps before the old line has let go of it.
        if (LogicalTreeHelper.GetParent(element) is Decorator holder)
        {
            holder.Child = null;
        }
    }

    private List<Insertion> Find(DocumentLine line)
    {
        var span = new SnapshotSpan(_view.PointAt(line.Offset), _view.PointAt(line.EndOffset));
        List<Insertion> found = [];
        foreach (var tag in _elements.GetTags(span))
        {
            foreach (var part in PartsOf(tag.Span, span))
            {
                found.Add(new Insertion(part.Start, tag.Tag.Ranking, () => Show(tag.Tag, part.Length)));
            }
        }

        foreach (var tag in _gaps.GetTags(span))
        {
            foreach (var part in PartsOf(tag.Span, span))
            {
                found.Add(new Insertion(part.Start, 0, () => new GapElement(tag.Tag, part.Length)));
            }
        }

        return [.. found.OrderBy(insertion => insertion.Offset).ThenBy(insertion => insertion.Rank)];
    }

    private IEnumerable<SnapshotSpan> PartsOf(IMappingSpan tag, SnapshotSpan line) =>
        tag.GetSpans(_view.TextSnapshot).Where(part => part.Start >= line.Start && part.End <= line.End);

    private InlineObjectElement Show(IntraTextAdornmentTag tag, int length)
    {
        Free(tag.Adornment);
        if (tag.RemovalCallback is not null)
        {
            _shown[tag.Adornment] = tag.RemovalCallback;
        }

        return new InlineObjectElement(length, new Border { Child = tag.Adornment, Tag = tag });
    }

    private void OnLayoutChanged(object? sender, TextViewLayoutChangedEventArgs e)
    {
        foreach (var (element, callback) in _shown.Where(shown => !_view.Area.TextView.IsAncestorOf(shown.Key)).ToList())
        {
            _shown.Remove(element);
            callback(null, element);
        }
    }

    private void OnTagsChanged(object? sender, BatchedTagsChangedEventArgs e)
    {
        foreach (var span in e.Spans.SelectMany(span => span.GetSpans(_view.TextSnapshot)))
        {
            _view.Area.TextView.Redraw(span.Start, span.Length);
        }
    }

    private sealed record Insertion(int Offset, double Rank, Func<VisualLineElement> Make);
}
