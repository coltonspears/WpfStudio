namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// A line of a text.
/// </summary>
public interface ITextDocumentSnapshotLine
{
    ITextDocumentSnapshot Document { get; }

    int LineNumber { get; }

    TextRange Text { get; }

    TextRange TextIncludingLineBreak { get; }

    int LineBreakLength { get; }

    string GetLineBreakText();
}
