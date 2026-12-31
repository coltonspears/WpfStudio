using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using WpfStudio.App.Controls.Editor;
using WpfStudio.App.Features.Documents;
using WpfStudio.Core.Text;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.App.Controls;

/// <summary>The commands of Edit > Lines and case, and going to the bracket, tag or use that belongs to the one at the caret.</summary>
public sealed partial class EditorSurface
{
    /// <summary>False when there is nothing here for the command to act on.</summary>
    internal bool RunTextCommand(TextCommand command) => command switch
    {
        TextCommand.JoinLines => JoinLines(),
        TextCommand.SortLines => ReplaceLines(lines => LineEdits.Sort(lines)),
        TextCommand.SortLinesDescending => ReplaceLines(lines => LineEdits.Sort(lines, descending: true)),
        TextCommand.RemoveDuplicateLines => ReplaceLines(LineEdits.RemoveDuplicates),
        TextCommand.Uppercase => ChangeCase(text => text.ToUpperInvariant()),
        TextCommand.Lowercase => ChangeCase(text => text.ToLowerInvariant()),
        TextCommand.MatchingBracket => GoToMatch(select: false),
        TextCommand.SelectToMatchingBracket => GoToMatch(select: true),
        TextCommand.NextUse => Uses.Go(forward: true),
        TextCommand.PreviousUse => Uses.Go(forward: false),
        _ => false,
    };

    /// <summary>The selected lines become one; without a selection of several, the caret's line takes in the next.</summary>
    private bool JoinLines()
    {
        if (IsReadOnly || TextArea.Selection is RectangleSelection) return false;
        var (first, last) = TouchedLines();
        if (first == last) last = first.NextLine;
        if (last is null) return false;
        var marker = ViewModel?.FileType.Comment is { } comment && comment != FileType.MarkupComment ? comment : null;
        var (text, join) = LineEdits.Join(LinesBetween(first, last), marker);
        var start = first.Offset;
        Document.Replace(start, last.EndOffset - start, text);
        TextArea.ClearSelection();
        CaretOffset = start + join;
        TextArea.Caret.BringCaretToView();
        return true;
    }

    /// <summary>Puts other lines in the place of the selected ones, and leaves them selected.</summary>
    private bool ReplaceLines(Func<IReadOnlyList<string>, IReadOnlyList<string>> change)
    {
        if (IsReadOnly || SelectionLength == 0 || TextArea.Selection is RectangleSelection) return false;
        var (first, last) = TouchedLines();
        if (first == last) return false;
        var lines = LinesBetween(first, last);
        var changed = change(lines);
        int start = first.Offset, length = last.EndOffset - start;
        if (!changed.SequenceEqual(lines, StringComparer.Ordinal))
        {
            var text = string.Join(TextUtilities.GetNewLineFromDocument(Document, first.LineNumber), changed);
            Document.Replace(start, length, text);
            length = text.Length;
        }
        Select(start, length);
        return true;
    }

    /// <summary>Changes the case of the selection, or of the word at the caret.</summary>
    private bool ChangeCase(Func<string, string> change)
    {
        if (IsReadOnly) return false;
        if (SelectionLength == 0)
        {
            if (WordAtCaret() is not { } word) return false;
            var caret = CaretOffset;
            Document.Replace(word.Start, word.Length, change(Document.GetText(word.Start, word.Length)));
            CaretOffset = caret;
            return true;
        }
        int start = SelectionStart, length = SelectionLength;
        var rectangle = TextArea.Selection is RectangleSelection;
        var parts = TextArea.Selection.Segments.Select(part => (part.StartOffset, part.Length)).OrderByDescending(part => part.StartOffset).ToArray();
        using (Document.RunUpdate())
        {
            foreach (var (offset, count) in parts) Document.Replace(offset, count, change(Document.GetText(offset, count)));
        }
        if (!rectangle) Select(start, length);
        return true;
    }

    private (int Start, int Length)? WordAtCaret()
    {
        int start = CaretOffset, end = start;
        while (start > 0 && IsWordPart(Document.GetCharAt(start - 1))) start--;
        while (end < Document.TextLength && IsWordPart(Document.GetCharAt(end))) end++;
        return end > start ? (start, end - start) : null;

        static bool IsWordPart(char c) => char.IsLetterOrDigit(c) || c == '_';
    }

    private List<string> LinesBetween(DocumentLine first, DocumentLine last)
    {
        var lines = new List<string>();
        for (var line = first; line is not null && line.LineNumber <= last.LineNumber; line = line.NextLine) lines.Add(Document.GetText(line));
        return lines;
    }

    private bool GoToMatch(bool select)
    {
        var caret = CaretOffset;
        if (MatchOf(caret) is not { } target) return false;
        if (select)
        {
            TextArea.Selection = Selection.Create(TextArea, caret, target);
        }
        else
        {
            TextArea.ClearSelection();
        }
        CaretOffset = target;
        TextArea.Caret.BringCaretToView();
        return true;
    }

    /// <summary>
    /// Where the partner of what is at the caret is: outside the other bracket of the pair or the other tag of the element. Without a
    /// bracket beside the caret, the opening bracket of the block it is in.
    /// </summary>
    private int? MatchOf(int caret)
    {
        if (EditorGuides.FindBrackets(Document, caret) is { } pair) return caret <= pair.First + 1 ? pair.Second + 1 : pair.First;
        if (ViewModel?.IsXaml == true) return MatchingTag(Text, caret);
        return EditorGuides.FindEnclosing(Document, caret);
    }

    /// <summary>From an element's start tag or content to its end, and from its end tag to its start.</summary>
    internal static int? MatchingTag(string text, int caret)
    {
        foreach (var range in XamlOutline.Around(text, caret, 0).OrderBy(range => range.Length))
        {
            var end = range.Start + range.Length;
            if (range.Length < 4 || end > text.Length || text[range.Start] != '<' || text[end - 1] != '>') continue;
            var closing = text.LastIndexOf("</", end - 1, range.Length, StringComparison.Ordinal);
            // A tag on its own is a piece of the element, not the element.
            if (closing == range.Start || closing < 0 && text[end - 2] != '/') continue;
            return caret >= (closing < 0 ? end - 2 : closing) ? range.Start : end;
        }
        return null;
    }
}
