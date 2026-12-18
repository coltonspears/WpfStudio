using WpfStudio.Core.Text;
using WpfStudio.Core.Wpf.XamlAbbreviation;

namespace WpfStudio.App.ViewModels;

public sealed partial class EditorViewModel
{
    /// <summary>
    /// Replaces <paramref name="length"/> characters at <paramref name="start"/> with <paramref name="expansion"/> as one
    /// undo step, indented to the line it starts on with this file's indentation. With <paramref name="asSnippet"/> and the
    /// editor on screen it goes in as a snippet, so Tab moves between its empty values and Enter finishes; otherwise the
    /// caret goes to the first empty value or, when there is none, to the end of the markup with <paramref name="caretAtEnd"/>
    /// and to its start without.
    /// </summary>
    internal void ReplaceWithXamlAbbreviation(int start, int length, XamlAbbreviationExpansion expansion, bool asSnippet, bool caretAtEnd)
    {
        if (IsReadOnly) return;
        var text = State.Content;
        start = Math.Clamp(start, 0, text.Length);
        length = Math.Clamp(length, 0, text.Length - start);
        // The editor replaces a selection with the snippet it inserts, in the same undo step; so the abbreviation is selected first.
        if (asSnippet && length > 0 && SnippetRequested is not null && SelectionRequested is not null)
        {
            RestoreSelection(start + length, start, length);
            if (SelectionStart == start && SelectionLength == length)
            {
                InsertSnippet(new CodeSnippet("", "XAML abbreviation", ".xaml", expansion.SnippetBody()));
                return;
            }
        }
        int lineEnd = text.IndexOf('\n', start);
        var newLine = lineEnd > 0 && text[lineEnd - 1] == '\r' || lineEnd < 0 && text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var rendered = expansion.Render(new(Indentation.Unit, newLine, XamlAbbreviationFinder.LineIndentation(text, start)));
        var edit = new TextReplacement(start, length, rendered.Text);
        if (ApplyReplacements?.Invoke([edit]) != true) State.Content = WhitespaceCleanup.Apply(text, [edit]);
        Navigate(start + (rendered.Fields.Count > 0 ? rendered.Fields[0] : caretAtEnd ? rendered.Text.Length : 0));
    }
}
