using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Operations;
using Microsoft.VisualStudio.Text.Operations.Standalone;

namespace WpfStudio.Extensions.Host.Editing.Undo;

/// <summary>
/// Finds undo lists. An open document has WpfStudio's own, anything else one that only extensions use.
/// </summary>
[Export(typeof(ITextUndoHistoryRegistry))]
internal sealed class UndoHistories : ITextUndoHistoryRegistry
{
    private readonly UndoHistoryRegistryImpl _others = new();

    /// <inheritdoc/>
    public ITextUndoHistory RegisterHistory(object context) => OfDocument(context) ?? _others.RegisterHistory(context);

    /// <inheritdoc/>
    public ITextUndoHistory GetHistory(object context) => OfDocument(context) ?? _others.GetHistory(context);

    /// <inheritdoc/>
    public bool TryGetHistory(object context, out ITextUndoHistory history)
    {
        if (OfDocument(context) is not { } own)
        {
            return _others.TryGetHistory(context, out history);
        }

        history = own;

        return true;
    }

    /// <inheritdoc/>
    public void AttachHistory(object context, ITextUndoHistory history)
    {
        if (OfDocument(context) is null)
        {
            _others.AttachHistory(context, history);
        }
    }

    /// <inheritdoc/>
    public void RemoveHistory(ITextUndoHistory history)
    {
        if (history is not DocumentUndoHistory)
        {
            _others.RemoveHistory(history);
        }
    }

    private static DocumentUndoHistory? OfDocument(object context) =>
        context is ITextBuffer buffer && buffer.Properties.TryGetProperty(typeof(DocumentUndoHistory), out DocumentUndoHistory history) ? history : null;
}
