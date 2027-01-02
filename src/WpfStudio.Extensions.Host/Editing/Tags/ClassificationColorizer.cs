using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Tagging;
using WpfStudio.Extensions.Host.Editing.Formats;
using WpfStudio.Extensions.Host.Editing.Views;
using WpfStudio.Extensions.Host.Editing.Words;

namespace WpfStudio.Extensions.Host.Editing.Tags;

/// <summary>
/// Gives text the look of what extensions classify it as, over WpfStudio's own colours.
/// </summary>
internal sealed class ClassificationColorizer : DocumentColorizingTransformer, IDisposable
{
    private readonly EditorView _view;
    private readonly ViewParts _parts;
    private readonly ITagAggregator<IClassificationTag> _tags;
    private readonly ClassificationFormatMap? _looks;

    /// <summary>
    /// Begins to colour.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="parts">Has the classifications and the looks.</param>
    public ClassificationColorizer(EditorView view, ViewParts parts)
    {
        _view = view;
        _parts = parts;
        _tags = parts.Tags.CreateTagAggregator<IClassificationTag>(view, TagAggregatorOptions.MapByContentType);
        _tags.TagsChanged += OnTagsChanged;
        _looks = parts.Classifications.GetClassificationFormatMap(view) as ClassificationFormatMap;
        _looks?.ClassificationFormatMappingChanged += OnLooksChanged;
        view.Area.TextView.LineTransformers.Add(this);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _view.Area.TextView.LineTransformers.Remove(this);
        _looks?.ClassificationFormatMappingChanged -= OnLooksChanged;
        _tags.TagsChanged -= OnTagsChanged;
        _tags.Dispose();
    }

    /// <inheritdoc/>
    protected override void ColorizeLine(DocumentLine line)
    {
        if (_looks is null || line.Length == 0 || !_view.TryDraw())
        {
            return;
        }

        var span = new SnapshotSpan(_view.TextSnapshot, line.Offset, line.Length);
        foreach (var tag in ReadTags(span, _looks))
        {
            var look = _looks.GetOwnProperties(tag.Tag.ClassificationType);
            foreach (var part in tag.Span.GetSpans(_view.TextSnapshot))
            {
                if (part.Intersection(span) is { IsEmpty: false } text)
                {
                    ChangeLinePart(text.Start, text.End, element => LookPainter.Paint(look, element.TextRunProperties));
                }
            }
        }
    }

    // The editor draws its own words itself, and knows more about them than it tells extensions.
    private IReadOnlyList<IMappingTagSpan<IClassificationTag>> ReadTags(SnapshotSpan span, ClassificationFormatMap looks) => _parts.Guard.CallExtensionPoint(
        () => _tags
            .GetTags(span)
            .Where(tag => tag.Tag is not CodeWordTag)
            .OrderBy(tag => looks.PlaceOf(tag.Tag.ClassificationType))
            .ToList(),
        []);

    private void OnTagsChanged(object? sender, TagsChangedEventArgs e) => _view.Area.Dispatcher.InvokeIfNeeded(() =>
    {
        foreach (var span in e.Span.GetSpans(_view.TextSnapshot))
        {
            _view.Area.TextView.Redraw(span.Start, span.Length);
        }
    });

    private void OnLooksChanged(object? sender, EventArgs e) => _view.Area.TextView.Redraw();
}
