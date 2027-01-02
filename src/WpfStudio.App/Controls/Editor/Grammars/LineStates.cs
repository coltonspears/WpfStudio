using ICSharpCode.AvalonEdit.Document;
using WpfStudio.Extensions.Grammars.Coloring;

namespace WpfStudio.App.Controls.Editor.Grammars;

/// <summary>
/// Remembers what each line of a text ended with, and which lines have to be read again after a change.
/// </summary>
internal sealed class LineStates : ILineTracker, IDisposable
{
    private readonly TextDocument _document;
    private readonly GrammarTokenizer _tokenizer;
    private readonly WeakLineTracker _tracker;
    private List<LineEnd> _lines = [];

    /// <summary>
    /// Creates it.
    /// </summary>
    /// <param name="document">The text.</param>
    /// <param name="tokenizer">Names the parts of its lines.</param>
    public LineStates(TextDocument document, GrammarTokenizer tokenizer)
    {
        _document = document;
        _tokenizer = tokenizer;
        _tracker = WeakLineTracker.Register(document, this);
        RebuildDocument();
    }

    /// <summary>
    /// The first line that has to be read. One after the last line when there is none.
    /// </summary>
    public int FirstUnread { get; private set; }

    /// <summary>
    /// What is open before a line. Null for the first line.
    /// </summary>
    /// <param name="number">The line's number.</param>
    public LineState? Before(int number) => number == 1 ? null : _lines[number - 2].State ?? _tokenizer.Start;

    /// <summary>
    /// A line has been read.
    /// </summary>
    /// <param name="number">The line's number.</param>
    /// <param name="state">What it ended with.</param>
    /// <returns>Whether that is something else than before, so that the next line means something else.</returns>
    public bool Set(int number, LineState state)
    {
        var line = _lines[number - 1];
        var isOther = !Equals(line.State, state);
        var hadState = line.State is not null;
        line.State = state;
        line.IsRead = true;
        if (isOther && number < _lines.Count)
        {
            _lines[number].IsRead = false;
            FirstUnread = Math.Min(FirstUnread, number + 1);
        }

        while (FirstUnread <= _lines.Count && _lines[FirstUnread - 1].IsRead)
        {
            FirstUnread++;
        }

        return isOther && hadState;
    }

    /// <inheritdoc/>
    public void Dispose() => _tracker.Deregister();

    /// <inheritdoc/>
    public void BeforeRemoveLine(DocumentLine line)
    {
        var number = line.LineNumber;
        _lines.RemoveAt(number - 1);
        Forget(number);
    }

    /// <inheritdoc/>
    public void SetLineLength(DocumentLine line, int newTotalLength) => Forget(line.LineNumber);

    /// <inheritdoc/>
    public void LineInserted(DocumentLine insertionPos, DocumentLine newLine)
    {
        var number = newLine.LineNumber;
        _lines.Insert(number - 1, new LineEnd());
        Forget(number);
    }

    /// <inheritdoc/>
    public void RebuildDocument()
    {
        _lines = [.. Enumerable.Range(0, _document.LineCount).Select(_ => new LineEnd())];
        FirstUnread = 1;
    }

    /// <inheritdoc/>
    public void ChangeComplete(DocumentChangeEventArgs e)
    {
    }

    private void Forget(int number)
    {
        if (number <= _lines.Count)
        {
            _lines[number - 1].IsRead = false;
        }

        FirstUnread = Math.Min(FirstUnread, number);
    }

    private sealed class LineEnd
    {
        public LineState? State { get; set; }

        public bool IsRead { get; set; }
    }
}
