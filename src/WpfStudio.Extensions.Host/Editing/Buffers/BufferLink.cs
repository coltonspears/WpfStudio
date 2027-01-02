using ICSharpCode.AvalonEdit.Document;
using Microsoft.VisualStudio.Text;

namespace WpfStudio.Extensions.Host.Editing.Buffers;

/// <summary>
/// Keeps the text that WpfStudio edits and the buffer that extensions see the same, whichever of them is changed.
/// </summary>
internal sealed class BufferLink : IDisposable
{
    private readonly TextDocument _document;
    private readonly ITextBuffer _buffer;
    private readonly TextEdits _pending = new();
    private readonly object _fromDocument = new();
    private bool _isWriting;

    /// <summary>
    /// Begins to keep both the same.
    /// </summary>
    /// <param name="document">The text that WpfStudio edits.</param>
    /// <param name="buffer">A buffer with the same text.</param>
    public BufferLink(TextDocument document, ITextBuffer buffer)
    {
        _document = document;
        _buffer = buffer;
        _document.Changed += OnDocumentChanged;
        _document.UpdateFinished += OnDocumentUpdated;
        // Extensions hear of their own change after the document has it, so that whatever they then look at is up to date.
        _buffer.ChangedHighPriority += OnBufferChanged;
    }

    /// <summary>
    /// The document has changes that the buffer doesn't have yet.
    /// </summary>
    public bool IsBehind => _document.IsInUpdate || _pending.All.Count > 0;

    /// <summary>
    /// Lets both go their own way.
    /// </summary>
    public void Dispose()
    {
        _document.Changed -= OnDocumentChanged;
        _document.UpdateFinished -= OnDocumentUpdated;
        _buffer.ChangedHighPriority -= OnBufferChanged;
    }

    private void OnDocumentChanged(object? sender, DocumentChangeEventArgs e)
    {
        if (!_isWriting)
        {
            _pending.Add(e.Offset, e.RemovalLength, e.InsertedText.Text);
        }
    }

    // A document can't be changed while it tells of a change. Extensions may answer with one, so they hear of it only here.
    private void OnDocumentUpdated(object? sender, EventArgs e)
    {
        if (_pending.All.Count == 0)
        {
            return;
        }

        using var edit = _buffer.CreateEdit(EditOptions.None, reiteratedVersionNumber: null, _fromDocument);
        var isAllowed = _pending.All.All(change => edit.Replace(change.Start, change.Length, change.Text));
        _pending.Clear();
        if (isAllowed)
        {
            edit.Apply();
        }

        // An extension can protect a part of the text, or refuse a change.
        if (!isAllowed || edit.Canceled)
        {
            Write([new TextEdit(0, _document.TextLength, _buffer.CurrentSnapshot.GetText())]);
        }
    }

    private void OnBufferChanged(object? sender, TextContentChangedEventArgs e)
    {
        if (!ReferenceEquals(e.EditTag, _fromDocument))
        {
            Write([.. e.Changes.Select(change => new TextEdit(change.OldPosition, change.OldLength, change.NewText))]);
        }
    }

    private void Write(IReadOnlyList<TextEdit> edits)
    {
        _document.BeginUpdate();
        try
        {
            _isWriting = true;
            foreach (var edit in edits.Reverse())
            {
                _document.Replace(edit.Start, edit.Length, edit.Text);
            }
        }
        finally
        {
            // What others change as the update ends is news for the buffer.
            _isWriting = false;
            _document.EndUpdate();
        }
    }
}
