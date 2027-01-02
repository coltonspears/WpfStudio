using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Highlighting;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Tagging;
using WpfStudio.Extensions.Host.Editing.Buffers;

namespace WpfStudio.Extensions.Host.Editing.Words;

/// <summary>
/// Tells extensions what kind of word each part of an open file is, as far as the editor's own colors tell. Many of them only want to
/// know whether a place is in a comment or a text.
/// </summary>
internal sealed class CodeWords : ITagger<IClassificationTag>
{
    private readonly OpenText _text;
    private readonly IClassificationTypeRegistryService _types;
    private readonly LineWords _lines = new();
    private readonly Dictionary<string, CodeWordTag?> _tags = [];
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private IHighlighter? _colors;
    private int _firstChanged = int.MaxValue;
    private int _lastChanged;

    /// <summary>
    /// Creates it.
    /// </summary>
    /// <param name="text">The open file.</param>
    /// <param name="types">The kinds of words that there are.</param>
    public CodeWords(OpenText text, IClassificationTypeRegistryService types)
    {
        _text = text;
        _types = types;
        WeakLineTracker.Register(text.Document, _lines);
    }

    /// <inheritdoc/>
    public event EventHandler<SnapshotSpanEventArgs>? TagsChanged;

    /// <inheritdoc/>
    public IEnumerable<ITagSpan<IClassificationTag>> GetTags(NormalizedSnapshotSpanCollection spans)
    {
        // The editor's colors belong to the window's thread, and go by its text rather than by the one that extensions see.
        if (spans.Count == 0 || !_dispatcher.CheckAccess() || _text.Link.IsBehind || FindColors() is not { } colors)
        {
            return [];
        }

        var now = _text.Buffer.CurrentSnapshot;
        var asked = new NormalizedSnapshotSpanCollection(now, spans.Select(span => span.TranslateTo(now, SpanTrackingMode.EdgeExclusive).Span));

        return asked.SelectMany(span => Read(span, colors)).ToList();
    }

    private IEnumerable<ITagSpan<IClassificationTag>> Read(SnapshotSpan asked, IHighlighter colors)
    {
        var line = _text.Document.GetLineByOffset(asked.Start);
        var last = _text.Document.GetLineByOffset(asked.End);

        // Until the colors have read this far, they don't know that a line is now part of a comment that begins above it.
        colors.UpdateHighlightingState(last.LineNumber - 1);
        while (line is not null && line.LineNumber <= last.LineNumber)
        {
            foreach (var word in _lines.Of(line, colors))
            {
                var span = new SnapshotSpan(asked.Snapshot, line.Offset + word.Start, word.Length);
                if (span.OverlapsWith(asked) && TagOf(word.Kind) is { } tag)
                {
                    yield return new TagSpan<IClassificationTag>(span, tag);
                }
            }

            line = line.NextLine;
        }
    }

    private CodeWordTag? TagOf(string kind)
    {
        if (!_tags.TryGetValue(kind, out var tag))
        {
            tag = _types.GetClassificationType(kind) is { } type ? new CodeWordTag(type) : null;
            _tags.Add(kind, tag);
        }

        return tag;
    }

    private IHighlighter? FindColors()
    {
        var colors = _text.Editors
            .Select(editor => editor.TextArea.TextView.Services.GetService(typeof(IHighlighter)))
            .OfType<IHighlighter>()
            .FirstOrDefault();

        if (!ReferenceEquals(colors, _colors))
        {
            _colors?.HighlightingStateChanged -= OnColorsChanged;
            _colors = colors;
            _colors?.HighlightingStateChanged += OnColorsChanged;
            _lines.Clear();
        }

        return colors;
    }

    private void OnColorsChanged(int fromLineNumber, int toLineNumber)
    {
        var last = Math.Min(toLineNumber, _text.Document.LineCount);
        for (var number = fromLineNumber; number <= last; number++)
        {
            _lines.Forget(_text.Document.GetLineByNumber(number));
        }

        // Extensions answer this by asking again, which isn't possible while the colors are being worked out.
        if (_lastChanged == 0)
        {
            _ = _dispatcher.InvokeAsync(TellOfChange, DispatcherPriority.Background);
        }

        _firstChanged = Math.Min(_firstChanged, fromLineNumber);
        _lastChanged = Math.Max(_lastChanged, last);
    }

    private void TellOfChange()
    {
        var document = _text.Document;
        var start = document.GetLineByNumber(Math.Min(_firstChanged, document.LineCount)).Offset;
        var end = document.GetLineByNumber(Math.Min(_lastChanged, document.LineCount)).EndOffset;
        _firstChanged = int.MaxValue;
        _lastChanged = 0;
        if (!_text.Link.IsBehind)
        {
            TagsChanged?.Invoke(this, new SnapshotSpanEventArgs(new SnapshotSpan(_text.Buffer.CurrentSnapshot, Span.FromBounds(start, end))));
        }
    }
}
