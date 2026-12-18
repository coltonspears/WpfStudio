namespace WpfStudio.Core.Text.MultiCaret;

/// <summary>One replacement in the text, at offsets of the text before any of the change is applied.</summary>
public readonly record struct MultiCaretEdit(int Offset, int Length, string Text);

/// <summary>
/// What one keystroke at every caret does: the replacements in document order, never overlapping (apply them from the last to
/// the first, or all at once), and the carets as they stand afterwards.
/// </summary>
public sealed record MultiCaretChange(IReadOnlyList<MultiCaretEdit> Edits, MultiCaretSet After)
{
    public bool ChangesText => Edits.Any(edit => edit.Length > 0 || edit.Text.Length > 0);
}

/// <summary>How the editor writes a line break and indents, for Enter, Tab and paste.</summary>
public readonly record struct MultiCaretTyping(string NewLine, int IndentationSize, bool ConvertTabsToSpaces);

/// <summary>
/// Typing, Enter, Tab, Backspace, Delete, cut, copy and paste at every caret. Each selection is replaced; each caret ends up
/// after what it inserted. Nothing here looks past the carets' own lines, so the cost follows the number of carets.
/// </summary>
public static class MultiCaretEditing
{
    /// <summary>Text typed at every caret, in place of every selection.</summary>
    public static MultiCaretChange Type(MultiCaretSet set, string input) =>
        Replace(set, range => (range.Start, range.End, input));

    /// <summary>Enter: a line break and the indentation of the caret's line, up to the caret when it is inside the indentation.</summary>
    public static MultiCaretChange NewLine(IMultiCaretText text, MultiCaretSet set, MultiCaretTyping typing) => Replace(set, range =>
    {
        var line = text.LineAt(range.Start);
        int indent = line.Start;
        while (indent < range.Start && text[indent] is ' ' or '\t') indent++;
        return (range.Start, range.End, typing.NewLine + text.Substring(line.Start, indent - line.Start));
    });

    /// <summary>Tab: spaces to the next tab stop, or a tab character, at every caret.</summary>
    public static MultiCaretChange Tab(IMultiCaretText text, MultiCaretSet set, MultiCaretTyping typing) => Replace(set, range =>
    {
        int size = Math.Max(1, typing.IndentationSize);
        if (!typing.ConvertTabsToSpaces) return (range.Start, range.End, "\t");
        int column = MultiCaretMotion.VisualColumn(text, text.LineAt(range.Start).Start, range.Start, size);
        return (range.Start, range.End, new string(' ', size - column % size));
    });

    /// <summary>Backspace: each selection, or the character before each caret (a surrogate pair or \r\n as one).</summary>
    public static MultiCaretChange Backspace(IMultiCaretText text, MultiCaretSet set, bool word = false) => Replace(set, range =>
        range.IsEmpty ? (word ? MultiCaretMotion.PreviousWord(text, range.Caret) : MultiCaretMotion.PreviousBoundary(text, range.Caret), range.Caret, "") : (range.Start, range.End, ""));

    /// <summary>Delete: each selection, or the character after each caret (a surrogate pair or \r\n as one).</summary>
    public static MultiCaretChange Delete(IMultiCaretText text, MultiCaretSet set, bool word = false) => Replace(set, range =>
        range.IsEmpty ? (range.Caret, word ? MultiCaretMotion.NextWord(text, range.Caret) : MultiCaretMotion.NextBoundary(text, range.Caret), "") : (range.Start, range.End, ""));

    /// <summary>
    /// Paste: when the text has exactly as many lines as there are carets, the first line goes to the first caret, the second
    /// to the second and so on (a final line break does not count as a line); otherwise every caret gets the whole text.
    /// </summary>
    public static MultiCaretChange Paste(MultiCaretSet set, string pasted, MultiCaretTyping typing)
    {
        if (SplitForCarets(pasted, set.Count) is { } lines) return Replace(set, (range, index) => (range.Start, range.End, lines[index]));
        string whole = NormalizeNewLines(pasted, typing.NewLine);
        return Replace(set, range => (range.Start, range.End, whole));
    }

    /// <summary>The lines of <paramref name="pasted"/> when there are exactly <paramref name="count"/> of them, more than one; otherwise null.</summary>
    public static IReadOnlyList<string>? SplitForCarets(string pasted, int count)
    {
        if (count < 2) return null;
        var lines = pasted.Split(["\r\n", "\n", "\r"], StringSplitOptions.None);
        if (lines.Length == count + 1 && lines[^1].Length == 0) lines = lines[..^1];
        return lines.Length == count ? lines : null;
    }

    /// <summary>
    /// What copy puts on the clipboard: the selected text of every selection, one per line. When nothing is selected, the
    /// line of every caret, each line once.
    /// </summary>
    public static string Copy(IMultiCaretText text, MultiCaretSet set, MultiCaretTyping typing)
    {
        var selected = set.Ranges.Where(range => !range.IsEmpty).Select(range => text.Substring(range.Start, range.Length)).ToArray();
        if (selected.Length > 0) return string.Join(typing.NewLine, selected);
        return string.Join(typing.NewLine, set.Ranges.Select(range => text.LineAt(range.Caret)).Distinct().Select(line => text.Substring(line.Start, line.Length)));
    }

    /// <summary>Cut: what <see cref="Copy"/> puts on the clipboard, and its removal: the selections, or the carets' whole lines.</summary>
    public static (string Copied, MultiCaretChange Change) Cut(IMultiCaretText text, MultiCaretSet set, MultiCaretTyping typing)
    {
        string copied = Copy(text, set, typing);
        if (set.Ranges.Any(range => !range.IsEmpty)) return (copied, Replace(set, range => (range.Start, range.End, "")));
        return (copied, Replace(set, range =>
        {
            var line = text.LineAt(range.Caret);
            if (line.DelimiterLength > 0 || line.Start == 0) return (line.Start, line.EndWithDelimiter, "");
            // The last line has no break of its own: the one before it goes with it, so no empty line is left.
            return (line.Start - text.LineAt(line.Start - 1).DelimiterLength, line.End, "");
        }));
    }

    /// <summary>Line breaks written the document's way.</summary>
    public static string NormalizeNewLines(string value, string newLine)
    {
        if (value.IndexOfAny(['\r', '\n']) < 0) return value;
        return string.Join(newLine, value.Split(["\r\n", "\n", "\r"], StringSplitOptions.None));
    }

    private static MultiCaretChange Replace(MultiCaretSet set, Func<MultiCaretRange, (int Start, int End, string Text)> plan) =>
        Replace(set, (range, _) => plan(range));

    // Each range in order gives the stretch it replaces and the new text; its caret lands after that text. A stretch that would
    // reach back into the one before it starts where that one ended, so two carets never remove the same character twice.
    private static MultiCaretChange Replace(MultiCaretSet set, Func<MultiCaretRange, int, (int Start, int End, string Text)> plan)
    {
        var edits = new MultiCaretEdit[set.Count];
        var after = new MultiCaretRange[set.Count];
        int shift = 0, previousEnd = 0;
        for (int i = 0; i < edits.Length; i++)
        {
            var range = set.Ranges[i];
            var (start, end, inserted) = plan(range, i);
            start = Math.Max(start, previousEnd);
            end = Math.Max(end, start);
            edits[i] = new(start, end - start, inserted);
            int caret = start + shift + inserted.Length;
            after[i] = MultiCaretRange.At(caret, range.Order);
            shift += inserted.Length - (end - start);
            previousEnd = end;
        }
        // The carets that remain are the same carets, so the search mode they were found by remains too.
        return new(edits, set.With(after));
    }
}
