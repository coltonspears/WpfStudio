using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Indentation;
using WpfStudio.Extensions.Host.Editing.Defaults;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Input;

/// <summary>
/// Lets an extension say how far new lines are indented.
/// </summary>
internal sealed class IndentRelay : IIndentationStrategy, IDisposable
{
    private readonly EditorView _view;
    private readonly SmartIndents _indents;
    private readonly IIndentationStrategy? _before;
    private TextAnchor? _waiting;

    /// <summary>
    /// Takes the place of the editor's own way, if an extension has another.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="indents">The extensions.</param>
    public IndentRelay(EditorView view, SmartIndents indents)
    {
        _view = view;
        _indents = indents;
        _before = view.Area.IndentationStrategy;
        if (indents.IsExtended(view))
        {
            view.Area.IndentationStrategy = this;
            view.TextBuffer.PostChanged += OnTextSettled;
        }
    }

    /// <inheritdoc/>
    public void IndentLine(TextDocument document, DocumentLine line)
    {
        _before?.IndentLine(document, line);
        if (_view.Text.Link.IsBehind)
        {
            // The line is so new that extensions don't know it. They are asked once they do.
            _waiting = document.CreateAnchor(line.Offset);
            _waiting.MovementType = AnchorMovementType.BeforeInsertion;

            return;
        }

        Indent(document, line);
    }

    /// <inheritdoc/>
    public void IndentLines(TextDocument document, int beginLine, int endLine)
    {
        for (var number = beginLine; number <= endLine; number++)
        {
            IndentLine(document, document.GetLineByNumber(number));
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _view.TextBuffer.PostChanged -= OnTextSettled;
        if (ReferenceEquals(_view.Area.IndentationStrategy, this))
        {
            _view.Area.IndentationStrategy = _before;
        }
    }

    private void OnTextSettled(object? sender, EventArgs e)
    {
        if (_waiting is not { } place)
        {
            return;
        }

        _waiting = null;
        if (place.IsDeleted)
        {
            return;
        }

        // One press of Enter is undone as one.
        var document = _view.Area.Document;
        document.UndoStack.StartContinuedUndoGroup();
        try
        {
            Indent(document, document.GetLineByOffset(place.Offset));
        }
        finally
        {
            document.UndoStack.EndUndoGroup();
        }
    }

    private void Indent(TextDocument document, DocumentLine line)
    {
        if (_indents.Ask(_view, _view.TextSnapshot.GetLineFromLineNumber(line.LineNumber - 1)) is not { } columns)
        {
            return;
        }

        var options = _view.Area.Options;
        var space = options.ConvertTabsToSpaces
            ? new string(' ', columns)
            : new string('\t', columns / options.IndentationSize) + new string(' ', columns % options.IndentationSize);
        var old = TextUtilities.GetLeadingWhitespace(document, line);
        if (document.GetText(old) != space)
        {
            document.Replace(old.Offset, old.Length, space, OffsetChangeMappingType.RemoveAndInsert);
        }
    }
}
