using System.Windows.Media;
using ICSharpCode.AvalonEdit.Rendering;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Tagging;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Tags;

/// <summary>
/// Draws something under or over the text for each tag of a kind that is on the screen.
/// </summary>
/// <typeparam name="T">The kind of tag.</typeparam>
internal abstract class TagRenderer<T> : IBackgroundRenderer, IDisposable
    where T : ITag
{
    private readonly EditorView _view;
    private readonly ITagAggregator<T> _tags;

    /// <summary>
    /// Begins to draw.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="parts">Has the tags and the looks.</param>
    protected TagRenderer(EditorView view, ViewParts parts)
    {
        _view = view;
        Formats = parts.Formats.GetEditorFormatMap(view);
        Formats.FormatMappingChanged += OnFormatsChanged;
        _tags = parts.Tags.CreateTagAggregator<T>(view);
        _tags.BatchedTagsChanged += OnTagsChanged;
        view.Area.TextView.BackgroundRenderers.Add(this);
    }

    /// <inheritdoc/>
    public abstract KnownLayer Layer { get; }

    /// <summary>
    /// The looks.
    /// </summary>
    protected IEditorFormatMap Formats { get; }

    /// <inheritdoc/>
    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (!textView.VisualLinesValid || textView.VisualLines.Count == 0 || !_view.TryDraw())
        {
            return;
        }

        var start = _view.PointAt(textView.VisualLines[0].FirstDocumentLine.Offset);
        var visible = new SnapshotSpan(start, _view.PointAt(textView.VisualLines.Last().LastDocumentLine.EndOffset));
        foreach (var tag in Order(_tags.GetTags(visible)))
        {
            foreach (var span in tag.Span.GetSpans(_view.TextSnapshot))
            {
                Draw(textView, drawingContext, tag.Tag, span);
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _view.Area.TextView.BackgroundRenderers.Remove(this);
        Formats.FormatMappingChanged -= OnFormatsChanged;
        _tags.BatchedTagsChanged -= OnTagsChanged;
        _tags.Dispose();
    }

    /// <summary>
    /// Puts the tags into the order in which they are drawn.
    /// </summary>
    /// <param name="tags">The tags.</param>
    protected virtual IEnumerable<IMappingTagSpan<T>> Order(IEnumerable<IMappingTagSpan<T>> tags) => tags;

    /// <summary>
    /// Draws one.
    /// </summary>
    /// <param name="textView">The lines on the screen.</param>
    /// <param name="drawing">Takes the drawing.</param>
    /// <param name="tag">The tag.</param>
    /// <param name="span">Its text.</param>
    protected abstract void Draw(TextView textView, DrawingContext drawing, T tag, SnapshotSpan span);

    private void OnTagsChanged(object? sender, BatchedTagsChangedEventArgs e) => _view.Area.TextView.InvalidateLayer(Layer);

    private void OnFormatsChanged(object? sender, FormatItemsEventArgs e) => _view.Area.TextView.InvalidateLayer(Layer);
}
