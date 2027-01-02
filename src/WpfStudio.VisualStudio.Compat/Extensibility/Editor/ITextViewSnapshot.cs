namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// An editor as it was at one moment.
/// </summary>
public interface ITextViewSnapshot : IDisposable, IEditable<ITextViewEditor>
{
    ITextDocumentSnapshot Document { get; }

    Selection Selection { get; }

    IReadOnlyList<Selection> Selections { get; }

    string FilePath { get; }

    Uri Uri { get; }
}
