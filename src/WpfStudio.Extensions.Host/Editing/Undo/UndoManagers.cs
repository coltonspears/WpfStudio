using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.BufferUndoManager.Implementation;
using Microsoft.VisualStudio.Text.Operations;

namespace WpfStudio.Extensions.Host.Editing.Undo;

/// <summary>
/// Gives each text what records its changes. For an open document WpfStudio does that already.
/// </summary>
/// <param name="histories">The undo lists.</param>
[Export(typeof(ITextBufferUndoManagerProvider))]
[method: ImportingConstructor]
internal sealed class UndoManagers(ITextUndoHistoryRegistry histories) : ITextBufferUndoManagerProvider
{
    /// <inheritdoc/>
    public ITextBufferUndoManager GetTextBufferUndoManager(ITextBuffer textBuffer) =>
        textBuffer.Properties.GetOrCreateSingletonProperty<ITextBufferUndoManager>(typeof(ITextBufferUndoManager), () => histories.RegisterHistory(textBuffer) is DocumentUndoHistory history
            ? new DocumentUndoManager(textBuffer, history)
            : new TextBufferUndoManager(textBuffer, histories));

    /// <inheritdoc/>
    public void RemoveTextBufferUndoManager(ITextBuffer textBuffer)
    {
        if (textBuffer.Properties.TryGetProperty(typeof(ITextBufferUndoManager), out ITextBufferUndoManager manager))
        {
            (manager as IDisposable)?.Dispose();
            textBuffer.Properties.RemoveProperty(typeof(ITextBufferUndoManager));
        }
    }
}
