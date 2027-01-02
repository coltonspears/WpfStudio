using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Highlighting;
using WpfStudio.Contracts;
using WpfStudio.Extensions.Grammars.Coloring;

namespace WpfStudio.App.Controls.Editor.Grammars;

/// <summary>
/// Colors a text by a grammar. What a line means depends on all lines before it, so that far down in a long text the lines first have the
/// colors that they would have on their own, until those before them have been read in idle time.
/// </summary>
internal sealed class GrammarHighlighter : IHighlighter
{
    private const int MostAtOnce = 300;

    private static readonly TimeSpan s_slice = TimeSpan.FromMilliseconds(8);

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly GrammarTokenizer _tokenizer;
    private readonly LineStates _states;
    private int _firstGuessed = int.MaxValue;
    private int _lastGuessed;
    private bool _isReading;
    private bool _isGone;

    /// <summary>
    /// Creates it.
    /// </summary>
    /// <param name="document">The text.</param>
    /// <param name="tokenizer">Names the parts of its lines.</param>
    public GrammarHighlighter(TextDocument document, GrammarTokenizer tokenizer)
    {
        Document = document;
        _tokenizer = tokenizer;
        _states = new LineStates(document, tokenizer);
    }

    /// <inheritdoc/>
    public event HighlightingStateChangedEventHandler? HighlightingStateChanged;

    /// <inheritdoc/>
    public IDocument Document { get; }

    /// <inheritdoc/>
    public HighlightingColor? DefaultTextColor => null;

    /// <inheritdoc/>
    public HighlightedLine HighlightLine(int lineNumber)
    {
        UpdateHighlightingState(lineNumber - 1);
        var line = Document.GetLineByNumber(lineNumber);
        var text = Document.GetText(line);
        if (_states.FirstUnread >= lineNumber)
        {
            return Color(line, Read(lineNumber, text));
        }

        _firstGuessed = Math.Min(_firstGuessed, lineNumber);
        _lastGuessed = Math.Max(_lastGuessed, lineNumber);

        return Color(line, _tokenizer.Read(text, _tokenizer.Start));
    }

    /// <summary>
    /// Finds the names of what would be typed at a place.
    /// </summary>
    /// <param name="offset">The place.</param>
    /// <returns>The names, or null when there is none.</returns>
    public ScopePath? NamesAt(int offset)
    {
        var line = Document.GetLineByOffset(offset);
        UpdateHighlightingState(line.LineNumber - 1);
        var text = Document.GetText(line.Offset, offset - line.Offset);

        return _tokenizer.NamesAfter(text, _states.Before(line.LineNumber));
    }

    /// <inheritdoc/>
    public IEnumerable<HighlightingColor> GetColorStack(int lineNumber) => [];

    /// <inheritdoc/>
    public void UpdateHighlightingState(int lineNumber)
    {
        if (lineNumber - _states.FirstUnread > MostAtOnce)
        {
            ReadLater();

            return;
        }

        while (_states.FirstUnread <= lineNumber)
        {
            ReadNext();
        }
    }

    /// <inheritdoc/>
    public void BeginHighlighting()
    {
    }

    /// <inheritdoc/>
    public void EndHighlighting()
    {
    }

    /// <inheritdoc/>
    public HighlightingColor? GetNamedColor(string name) => null;

    /// <inheritdoc/>
    public void Dispose()
    {
        _isGone = true;
        _states.Dispose();
    }

    private void ReadLater()
    {
        if (!_isReading)
        {
            _isReading = true;
            _dispatcher.InvokeAsync(ReadSlice, DispatcherPriority.Background).Task.Forget();
        }
    }

    private void ReadSlice()
    {
        _isReading = false;
        if (_isGone)
        {
            return;
        }

        var end = Environment.TickCount64 + (long)s_slice.TotalMilliseconds;
        var last = Math.Min(_lastGuessed, Document.LineCount);
        while (_states.FirstUnread < last && Environment.TickCount64 < end)
        {
            ReadNext();
        }

        if (_states.FirstUnread < last)
        {
            ReadLater();

            return;
        }

        var first = Math.Min(_firstGuessed, last);
        _firstGuessed = int.MaxValue;
        _lastGuessed = 0;
        if (first > 0)
        {
            HighlightingStateChanged?.Invoke(first, last);
        }
    }

    private void ReadNext()
    {
        var number = _states.FirstUnread;
        Read(number, Document.GetText(Document.GetLineByNumber(number)));
    }

    private NamedLine Read(int number, string text)
    {
        var read = _tokenizer.Read(text, _states.Before(number));
        if (_states.Set(number, read.End) && number < Document.LineCount)
        {
            // What began or ended in this line changes the one below, which isn't drawn again by itself.
            HighlightingStateChanged?.Invoke(number + 1, number + 1);
        }

        return read;
    }

    private HighlightedLine Color(IDocumentLine line, NamedLine read)
    {
        var colored = new HighlightedLine(Document, line);
        foreach (var span in read.Spans)
        {
            if (ScopeColors.Find(span.Scopes) is not { } color)
            {
                continue;
            }

            // A text and its quotation marks have names of their own, but are drawn as one.
            if (colored.Sections.LastOrDefault() is { } last && ReferenceEquals(last.Color, color) && last.Offset + last.Length == line.Offset + span.Start)
            {
                last.Length += span.Length;
            }
            else
            {
                colored.Sections.Add(new HighlightedSection
                {
                    Offset = line.Offset + span.Start,
                    Length = span.Length,
                    Color = color
                });
            }
        }

        return colored;
    }
}
