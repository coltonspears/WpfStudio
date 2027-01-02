using ICSharpCode.AvalonEdit.Document;
using WpfStudio.Contracts;
using WpfStudio.Extensibility.Languages;

namespace WpfStudio.App.Controls;

/// <summary>
/// Editor commands that Visual Studio's two-key shortcuts reach through the keymap: comment and uncomment the touched
/// lines (Ctrl+K, Ctrl+C and Ctrl+K, Ctrl+U, which do one thing each, unlike Ctrl+/ which toggles), and fold or unfold
/// the block at the caret (Ctrl+M, Ctrl+M).
/// </summary>
public sealed partial class EditorSurface
{
    /// <summary>
    /// Comments the touched lines or takes their markers away. An extension that knows the language better does it in its own way.
    /// </summary>
    /// <param name="command">Which of the two.</param>
    /// <returns>False when nobody knows how.</returns>
    internal bool Comment(CodeCommand command) => Asks(command) || SetLineComments(command == CodeCommand.Comment);

    /// <summary>
    /// Opens the menu of what can be done at the caret.
    /// </summary>
    internal void ShowQuickActions()
    {
        if (ViewModel is { } file)
        {
            ShowQuickActionsAsync(file).Forget(file.ReportFault);
        }
    }

    /// <summary>
    /// Comments the touched lines (<paramref name="comment"/> true), even ones that already are, as Visual Studio does; or
    /// removes one comment marker from each touched line that has one. XAML and XML wrap or unwrap the lines in one
    /// comment. False in a read-only editor or a language without comments this knows how to write.
    /// </summary>
    internal bool SetLineComments(bool comment)
    {
        if (IsReadOnly || ViewModel is not { } vm) return false;
        var extension = vm.State.Extension;
        if (extension is ".xaml" or ".xml" or ".csproj" or ".props" or ".targets" or ".resx")
        {
            if (IsBlockCommented("<!--", "-->") != comment) ToggleBlockComment("<!--", "-->");
            return true;
        }
        var marker = extension switch { ".cs" => "//", ".sql" => "--", _ => vm.FileType.Rules?.LineComment };
        if (marker is null)
        {
            return vm.FileType.Rules?.BlockComment is { } block && (IsBlockCommented(block.Open, block.Close) == comment || ToggleRuleComment(vm));
        }

        var (first, last) = TouchedLines();
        var lines = new List<(DocumentLine Line, int Indent)>();
        for (var line = first; line is not null && line.LineNumber <= last.LineNumber; line = line.NextLine)
        {
            int indent = TextUtilities.GetLeadingWhitespace(Document, line).Length;
            if (indent < line.Length) lines.Add((line, indent));
        }
        if (lines.Count == 0) return true;
        int column = lines.Min(item => item.Indent);
        using (Document.RunUpdate())
            foreach (var (line, indent) in lines.AsEnumerable().Reverse())
            {
                if (comment) { Document.Insert(line.Offset + column, marker + " "); continue; }
                int at = line.Offset + indent;
                if (line.Length - indent < marker.Length || Document.GetText(at, marker.Length) != marker) continue;
                int length = marker.Length;
                if (at + length < line.EndOffset && Document.GetCharAt(at + length) == ' ') length++;
                Document.Remove(at, length);
            }
        return true;
    }

    private bool Asks(CodeCommand command) => ViewModel is { IsReadOnly: false, CodeHelp: { } help } file && help.TryRun(file.State.Path, command);

    // The same text that ToggleBlockComment looks at: the selection, or the touched lines without their indentation.
    private bool IsBlockCommented(string open, string close)
    {
        var (first, last) = TouchedLines();
        int start = SelectionLength > 0 ? SelectionStart : first.Offset + TextUtilities.GetLeadingWhitespace(Document, first).Length;
        int end = SelectionLength > 0 ? SelectionStart + SelectionLength : last.EndOffset;
        var trimmed = Document.GetText(start, Math.Max(0, end - start)).Trim();
        return trimmed.Length >= open.Length + close.Length && trimmed.StartsWith(open, StringComparison.Ordinal) && trimmed.EndsWith(close, StringComparison.Ordinal);
    }

    /// <summary>Folds or unfolds the block at the caret. False when there is none, or folding is off.</summary>
    internal bool ToggleFoldAtCaret() => _folding.ToggleAt(CaretOffset);

    /// <summary>
    /// Opens or hides the documentation comment at the caret. False when there is none, or comments are not hidden.
    /// </summary>
    internal bool ToggleDocumentationAtCaret() => _documentation.ToggleAtCaret();
}
