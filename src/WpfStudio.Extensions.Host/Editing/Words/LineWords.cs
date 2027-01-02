using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Highlighting;
using Microsoft.VisualStudio.Language.StandardClassification;

namespace WpfStudio.Extensions.Host.Editing.Words;

/// <summary>
/// Remembers the words of each line, because extensions often ask for those of a whole file after every letter.
/// </summary>
internal sealed class LineWords : ILineTracker
{
    private readonly Dictionary<DocumentLine, IReadOnlyList<CodeWord>> _known = [];

    /// <summary>
    /// The words of a line.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="colors">Colors the text.</param>
    public IReadOnlyList<CodeWord> Of(DocumentLine line, IHighlighter colors)
    {
        if (_known.TryGetValue(line, out var words))
        {
            return words;
        }

        words = Read(colors.HighlightLine(line.LineNumber));

        // The editor library doesn't tell when a comment that begins above reaches the last line.
        if (line.NextLine is not null)
        {
            _known[line] = words;
        }

        return words;
    }

    /// <summary>
    /// The words of a line are others now.
    /// </summary>
    /// <param name="line">The line.</param>
    public void Forget(DocumentLine line) => _known.Remove(line);

    /// <summary>
    /// Everything is colored anew.
    /// </summary>
    public void Clear() => _known.Clear();

    /// <inheritdoc/>
    public void BeforeRemoveLine(DocumentLine line) => Forget(line);

    /// <inheritdoc/>
    public void SetLineLength(DocumentLine line, int newTotalLength) => Forget(line);

    /// <inheritdoc/>
    public void LineInserted(DocumentLine insertionPos, DocumentLine newLine) => Forget(insertionPos);

    /// <inheritdoc/>
    public void RebuildDocument() => Clear();

    /// <inheritdoc/>
    public void ChangeComplete(DocumentChangeEventArgs e)
    {
    }

    private static List<CodeWord> Read(HighlightedLine line)
    {
        var kinds = new string?[line.DocumentLine.Length];
        foreach (var section in line.Sections)
        {
            // A section within another one comes after it, and says more about its text.
            Array.Fill(kinds, WordKinds.Of(section.Color?.Name), section.Offset - line.DocumentLine.Offset, section.Length);
        }

        var text = line.Document.GetText(line.DocumentLine);
        for (var index = 0; index < kinds.Length; index++)
        {
            if (kinds[index] == WordKinds.Punctuation && Signs.IsOperator(text, index))
            {
                kinds[index] = PredefinedClassificationTypeNames.Operator;
            }
        }

        var words = new List<CodeWord>();
        var start = 0;
        for (var end = 1; end <= kinds.Length; end++)
        {
            if (end < kinds.Length && kinds[end] == kinds[start])
            {
                continue;
            }

            if (kinds[start] is { } kind)
            {
                words.Add(new CodeWord(start, end - start, kind));
            }

            start = end;
        }

        return words;
    }
}
