using System.Text;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;

namespace WpfStudio.Core.Formatting;

/// <summary>Whether a formatter's answer may be applied to the editor's text by offset.</summary>
public static class FormattingResults
{
    /// <summary>
    /// The edits of a one-document result for exactly <paramref name="text"/>: none when the result is for another document
    /// or version, and null when it is for this one but was computed from different text (its hash does not match), so
    /// its offsets would land in the wrong places.
    /// </summary>
    public static IReadOnlyList<TextEdit>? EditsFor(WorkspaceEditResult result, string path, long version, string text)
    {
        if (result.Documents.Count != 1 || result.Documents[0] is not { } document || document.Version != version
            || !Path.GetFullPath(document.Path).Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)) return [];
        return document.ExpectedTextHash == DocumentStore.Hash(Encoding.UTF8.GetBytes(text)) ? document.Edits : null;
    }
}
