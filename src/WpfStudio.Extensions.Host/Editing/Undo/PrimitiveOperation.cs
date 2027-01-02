using ICSharpCode.AvalonEdit.Document;
using Microsoft.VisualStudio.Text.Operations;

namespace WpfStudio.Extensions.Host.Editing.Undo;

/// <summary>
/// Something other than a change of the text that an extension wants undone along with it.
/// </summary>
/// <param name="primitive">What the extension does.</param>
internal sealed class PrimitiveOperation(ITextUndoPrimitive primitive) : IUndoableOperation
{
    /// <inheritdoc/>
    public void Undo()
    {
        if (primitive.CanUndo)
        {
            primitive.Undo();
        }
    }

    /// <inheritdoc/>
    public void Redo()
    {
        if (primitive.CanRedo)
        {
            primitive.Do();
        }
    }
}
