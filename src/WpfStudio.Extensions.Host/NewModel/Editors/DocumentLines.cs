using System.Collections;
using Microsoft.VisualStudio.Extensibility.Editor;

namespace WpfStudio.Extensions.Host.NewModel.Editors;

/// <summary>
/// The lines of a text, made as they are asked for.
/// </summary>
/// <param name="text">The text.</param>
internal sealed class DocumentLines(DocumentText text) : IReadOnlyList<ITextDocumentSnapshotLine>
{
    /// <inheritdoc/>
    public int Count => text.Snapshot.LineCount;

    /// <inheritdoc/>
    public ITextDocumentSnapshotLine this[int index] => new DocumentLine(text, text.Snapshot.GetLineFromLineNumber(index));

    /// <inheritdoc/>
    public IEnumerator<ITextDocumentSnapshotLine> GetEnumerator()
    {
        for (var index = 0; index < Count; index++)
        {
            yield return this[index];
        }
    }

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
