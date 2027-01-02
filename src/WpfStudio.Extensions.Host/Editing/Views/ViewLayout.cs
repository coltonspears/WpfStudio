using System.Windows.Threading;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Formatting;
using AvalonLine = ICSharpCode.AvalonEdit.Rendering.VisualLine;
using TextView = ICSharpCode.AvalonEdit.Rendering.TextView;

namespace WpfStudio.Extensions.Host.Editing.Views;

/// <summary>
/// Follows which lines AvalonEdit lays out, and tells the view what is new each time.
/// </summary>
internal sealed class ViewLayout : IDisposable
{
    // Of every editor, because two of them can follow each other.
    private static int s_tellings;

    private readonly EditorView _view;
    private readonly TextView _textView;
    private Dictionary<AvalonLine, IReadOnlyList<ViewLine>> _known = [];
    private ViewLines _lines;
    private ViewState? _state;
    private ViewState? _toldState;
    private bool _hasNews;
    private bool _isAsked;
    private bool _isTellingLater;

    /// <summary>
    /// Begins to follow the lines.
    /// </summary>
    /// <param name="view">The editor.</param>
    public ViewLayout(EditorView view)
    {
        _view = view;
        _textView = view.Area.TextView;
        _lines = new ViewLines(view, []);
        _textView.VisualLinesChanged += OnLinesChanged;
    }

    /// <summary>
    /// The view is telling extensions about new lines.
    /// </summary>
    public bool IsTelling { get; private set; }

    /// <summary>
    /// The lines on the screen. Lays them out first if something has changed.
    /// </summary>
    public ViewLines Lines
    {
        get
        {
            // An extension asks in the middle of its own work, such as drawing. To hear of a layout there would start that work again.
            _isAsked = true;
            try
            {
                Ensure();
            }
            finally
            {
                _isAsked = false;
            }

            return _lines;
        }
    }

    /// <summary>
    /// A line wherever it is in the text.
    /// </summary>
    /// <param name="point">A position in it.</param>
    public ViewLine LineOf(SnapshotPoint point)
    {
        if (Lines.GetTextViewLineContainingBufferPosition(point) is ViewLine shown)
        {
            return shown;
        }

        var visual = _textView.GetOrConstructVisualLine(_textView.Document.GetLineByOffset(point.Position));

        return Describe(visual).First(line => line.ContainsBufferPosition(point));
    }

    /// <summary>
    /// Lays the lines out now instead of with the next frame. Microsoft's parts, such as the one for several carets, expect to hear of
    /// new lines before the call that changes the text comes back.
    /// </summary>
    public void Update()
    {
        Ensure();
        Read();
        if (!IsTelling)
        {
            Tell();
        }
    }

    /// <summary>
    /// Reads the lines again, and tells the view if there is any news.
    /// </summary>
    public void Read()
    {
        // During a group of changes the lines are ahead of what extensions know. They are read again when it ends.
        if (!_textView.VisualLinesValid || _textView.Document is null or { IsInUpdate: true } || _view.IsClosed)
        {
            return;
        }

        var snapshot = _view.TextSnapshot;
        var before = _known;

        // AvalonEdit lays out nothing in an editor without a height. Extensions count on a line, and some set the height by it.
        IReadOnlyList<AvalonLine> visuals = _textView.VisualLines.Count > 0
            ? _textView.VisualLines
            : [_textView.GetOrConstructVisualLine(_textView.Document.GetLineByNumber(1))];
        var added = visuals.Where(visual => !before.ContainsKey(visual)).ToList();
        if (_state is not null && added.Count == 0 && visuals.Count == before.Count && IsSame(_state, snapshot))
        {
            return;
        }

        _known = visuals.ToDictionary(visual => visual, visual => before.TryGetValue(visual, out var kept) ? kept : Describe(visual));
        foreach (var line in before.Where(pair => !_known.ContainsKey(pair.Key)).SelectMany(pair => pair.Value))
        {
            line.Dispose();
        }

        var old = before.Keys
            .Where(_known.ContainsKey)
            .SelectMany(visual => _known[visual])
            .ToList();
        foreach (var line in old)
        {
            line.Keep(snapshot);
        }

        _lines.Invalidate();
        _lines = new ViewLines(_view, [.. visuals.SelectMany(visual => _known[visual])]);
        _state = new ViewState(_view);
        _hasNews = true;
        if (IsTelling || _isAsked)
        {
            TellLater();
        }
        else
        {
            Tell();
        }
    }

    /// <inheritdoc/>
    public void Dispose() => _textView.VisualLinesChanged -= OnLinesChanged;

    private bool IsSame(ViewState state, ITextSnapshot snapshot) =>
        state.EditSnapshot == snapshot
        && state.ViewportLeft == _view.ViewportLeft
        && state.ViewportTop == _view.ViewportTop
        && state.ViewportWidth == _view.ViewportWidth
        && state.ViewportHeight == _view.ViewportHeight;

    private void Ensure()
    {
        if (!_textView.VisualLinesValid && _textView.Document is { IsInUpdate: false })
        {
            _textView.EnsureVisualLines();
        }
    }

    // An extension may change a view each time it hears of a layout. Then the user's own input has to come in between.
    private void TellLater()
    {
        if (_isTellingLater)
        {
            return;
        }

        _isTellingLater = true;
        _ = _textView.Dispatcher.BeginInvoke(
            () =>
            {
                _isTellingLater = false;
                Tell();
            },
            s_tellings > 0 ? DispatcherPriority.Input : DispatcherPriority.Normal);
    }

    private void Tell()
    {
        if (!_hasNews || _state is null || _view.IsClosed)
        {
            return;
        }

        _hasNews = false;
        var lines = _known.Values
            .SelectMany(part => part)
            .ToList();
        var change = new TextViewLayoutChangedEventArgs(
            _toldState ?? _state,
            _state,
            [.. lines.Where(line => line.Change == TextViewLineChange.NewOrReformatted)],
            [.. lines.Where(line => line.Change == TextViewLineChange.Translated)]);
        _toldState = _state;
        foreach (var line in lines)
        {
            line.OnTold();
        }

        IsTelling = true;
        s_tellings++;
        try
        {
            _view.OnLayoutChanged(change);
        }
        finally
        {
            s_tellings--;
            IsTelling = false;
        }

        _view.OnLayoutTold();
    }

    private List<ViewLine> Describe(AvalonLine visual) => [.. visual.TextLines.Select(text => new ViewLine(_view, visual, text))];

    private void OnLinesChanged(object? sender, EventArgs e) => Read();
}
