namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// What changed in an editor.
/// </summary>
public class TextViewChangedArgs
{
    public TextViewChangedArgs(ITextViewSnapshot beforeTextView, ITextViewSnapshot afterTextView, IReadOnlyList<TextEdit> edits)
    {
        BeforeTextView = beforeTextView;
        AfterTextView = afterTextView;
        Edits = edits;
    }

    public ITextViewSnapshot BeforeTextView { get; }

    public ITextViewSnapshot AfterTextView { get; }

    public IReadOnlyList<TextEdit> Edits { get; }
}
