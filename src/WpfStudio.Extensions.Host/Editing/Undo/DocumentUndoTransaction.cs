using ICSharpCode.AvalonEdit.Document;
using Microsoft.VisualStudio.Text.Operations;

namespace WpfStudio.Extensions.Host.Editing.Undo;

/// <summary>
/// Changes that are undone together.
/// </summary>
internal sealed class DocumentUndoTransaction : ITextUndoTransaction
{
    private readonly DocumentUndoHistory _history;
    private readonly List<ITextUndoPrimitive> _primitives = [];
    private readonly ITextSourceVersion _start;

    /// <summary>
    /// Begins the transaction.
    /// </summary>
    /// <param name="history">The undo list.</param>
    /// <param name="parent">The transaction that this one is part of.</param>
    /// <param name="description">What is done.</param>
    public DocumentUndoTransaction(DocumentUndoHistory history, ITextUndoTransaction? parent, string description)
    {
        _history = history;
        _start = history.Document.Version;
        Parent = parent;
        Description = description;
        history.Document.UndoStack.StartUndoGroup();
    }

    /// <inheritdoc/>
    public string Description { get; set; }

    /// <inheritdoc/>
    public UndoTransactionState State { get; private set; } = UndoTransactionState.Open;

    /// <inheritdoc/>
    public ITextUndoHistory History => _history;

    /// <inheritdoc/>
    public IList<ITextUndoPrimitive> UndoPrimitives => _primitives.AsReadOnly();

    /// <inheritdoc/>
    public ITextUndoTransaction? Parent { get; }

    /// <inheritdoc/>
    public bool CanUndo => State == UndoTransactionState.Completed;

    /// <inheritdoc/>
    public bool CanRedo => false;

    /// <inheritdoc/>
    public IMergeTextUndoTransactionPolicy? MergePolicy { get; set; }

    /// <inheritdoc/>
    public void AddUndo(ITextUndoPrimitive undo)
    {
        undo.Parent = this;
        _primitives.Add(undo);
        _history.Document.UndoStack.Push(new PrimitiveOperation(undo));
    }

    /// <inheritdoc/>
    public void Complete() => End(UndoTransactionState.Completed);

    /// <inheritdoc/>
    public void Cancel()
    {
        if (State != UndoTransactionState.Open)
        {
            return;
        }

        End(UndoTransactionState.Canceled);
        // Inside another group the changes can't be taken back on their own. They go when that one is undone.
        var stack = _history.Document.UndoStack;
        var hasChanged = _primitives.Count > 0 || _start.CompareAge(_history.Document.Version) != 0;
        if (Parent is null && hasChanged && stack.CanUndo)
        {
            stack.Undo();
            stack.ClearRedoStack();
        }
    }

    /// <inheritdoc/>
    public void Do() => throw new NotSupportedException("Only the whole undo list can repeat what was undone.");

    /// <inheritdoc/>
    public void Undo() => throw new NotSupportedException("Only the whole undo list can undo.");

    /// <inheritdoc/>
    public void Dispose() => Cancel();

    private void End(UndoTransactionState state)
    {
        if (State != UndoTransactionState.Open)
        {
            return;
        }

        State = state;
        _history.Document.UndoStack.EndUndoGroup();
        _history.Leave(this);
    }
}
