using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Operations;

namespace WpfStudio.Extensions.Host.Editing.Undo;

/// <summary>
/// An open document together with its undo list.
/// </summary>
/// <param name="buffer">The text.</param>
/// <param name="history">The undo list.</param>
internal sealed class DocumentUndoManager(ITextBuffer buffer, DocumentUndoHistory history) : ITextBufferUndoManager
{
    /// <inheritdoc/>
    public ITextBuffer TextBuffer => buffer;

    /// <inheritdoc/>
    public ITextUndoHistory TextBufferUndoHistory => history;

    /// <inheritdoc/>
    public void UnregisterUndoHistory()
    {
        // The list belongs to the document and stays as long as that is open.
    }
}
