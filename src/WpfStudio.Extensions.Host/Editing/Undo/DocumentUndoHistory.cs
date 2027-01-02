using ICSharpCode.AvalonEdit.Document;
using Microsoft.VisualStudio.Text.Operations;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Host.Editing.Undo;

/// <summary>
/// The undo list of a document, for extensions. What they do stands in the same list as what the user types.
/// </summary>
/// <param name="document">The document.</param>
internal sealed class DocumentUndoHistory(TextDocument document) : ITextUndoHistory
{
    /// <inheritdoc/>
    public event EventHandler<TextUndoRedoEventArgs>? UndoRedoHappened;

    /// <inheritdoc/>
    public event EventHandler<TextUndoTransactionCompletedEventArgs>? UndoTransactionCompleted;

    /// <summary>
    /// The document.
    /// </summary>
    public TextDocument Document => document;

    /// <inheritdoc/>
    public PropertyCollection Properties { get; } = new();

    /// <inheritdoc/>
    public IEnumerable<ITextUndoTransaction> UndoStack => [];

    /// <inheritdoc/>
    public IEnumerable<ITextUndoTransaction> RedoStack => [];

    /// <inheritdoc/>
    public ITextUndoTransaction? LastUndoTransaction => null;

    /// <inheritdoc/>
    public ITextUndoTransaction? LastRedoTransaction => null;

    /// <inheritdoc/>
    public bool CanUndo => document.UndoStack.CanUndo;

    /// <inheritdoc/>
    public bool CanRedo => document.UndoStack.CanRedo;

    /// <inheritdoc/>
    public string UndoDescription => "";

    /// <inheritdoc/>
    public string RedoDescription => "";

    /// <inheritdoc/>
    public ITextUndoTransaction? CurrentTransaction { get; private set; }

    /// <inheritdoc/>
    public TextUndoHistoryState State { get; private set; } = TextUndoHistoryState.Idle;

    /// <inheritdoc/>
    public ITextUndoTransaction CreateTransaction(string description)
    {
        var transaction = new DocumentUndoTransaction(this, CurrentTransaction, description);
        CurrentTransaction = transaction;

        return transaction;
    }

    /// <inheritdoc/>
    public void Undo(int count) => Repeat(TextUndoHistoryState.Undoing, count);

    /// <inheritdoc/>
    public void Redo(int count) => Repeat(TextUndoHistoryState.Redoing, count);

    /// <summary>
    /// A transaction has ended.
    /// </summary>
    /// <param name="transaction">The transaction.</param>
    public void Leave(DocumentUndoTransaction transaction)
    {
        CurrentTransaction = transaction.Parent;
        if (transaction.State == UndoTransactionState.Completed)
        {
            UndoTransactionCompleted?.Invoke(this, new TextUndoTransactionCompletedEventArgs(transaction, TextUndoTransactionCompletionResult.TransactionAdded));
        }
    }

    private void Repeat(TextUndoHistoryState direction, int count)
    {
        State = direction;
        try
        {
            for (var step = 0; step < count && (direction == TextUndoHistoryState.Undoing ? CanUndo : CanRedo); step++)
            {
                if (direction == TextUndoHistoryState.Undoing)
                {
                    document.UndoStack.Undo();
                }
                else
                {
                    document.UndoStack.Redo();
                }
            }

            UndoRedoHappened?.Invoke(this, new TextUndoRedoEventArgs(direction, null));
        }
        finally
        {
            State = TextUndoHistoryState.Idle;
        }
    }
}
