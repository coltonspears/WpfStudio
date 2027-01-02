using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.LanguageServers.Protocol;

namespace WpfStudio.LanguageServers.Texts;

/// <summary>
/// Translates changes.
/// </summary>
internal static class TextLinesEx
{
    /// <summary>
    /// A change with places in the whole text.
    /// </summary>
    /// <param name="lines">The text.</param>
    /// <param name="edit">The change.</param>
    public static DocumentEdit EditOf(this TextLines lines, TextEdit edit)
    {
        var start = lines.OffsetAt(edit.Range.Start);

        return new DocumentEdit(start, Math.Max(0, lines.OffsetAt(edit.Range.End) - start), edit.NewText);
    }
}
