namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// Changes an editor.
/// </summary>
public interface ITextViewEditor
{
    void SetSelections(IEnumerable<Selection> selections);
}
