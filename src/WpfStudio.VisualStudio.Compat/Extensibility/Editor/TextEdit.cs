namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// A change of a text.
/// </summary>
public sealed class TextEdit
{
    public TextEdit(TextRange range, string text)
    {
        Range = range;
        Text = text;
    }

    public TextRange Range { get; }

    public string Text { get; }
}
