using System.Text;
using WpfStudio.Core.Text.ClipboardHistory;

namespace WpfStudio.Core.Text.PasteAs;

/// <summary>
/// The edits a paste makes to a document, and where the caret goes after it. All of a paste's edits are applied together,
/// so one Ctrl+Z takes the whole paste back.
/// </summary>
public sealed record PasteAsPlan(IReadOnlyList<TextReplacement> Edits, int Caret)
{
    /// <summary>
    /// The document after the edits, applied as the editor applies them: from the last offset back, and edits that share
    /// an offset in their listed order, so each later one goes in before the earlier one's text.
    /// </summary>
    public string ApplyTo(string document)
    {
        var builder = new StringBuilder(document);
        foreach (var edit in Edits.OrderByDescending(edit => edit.Start)) builder.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.Text);
        return builder.ToString();
    }
}

/// <summary>How pasted text goes into a document: over the selection, at the caret, above the line or as a column.</summary>
public static class PasteAsInsertion
{
    /// <summary>The document's line ending, judged by its first line break; <see cref="Environment.NewLine"/> for a single line.</summary>
    public static string NewLine(string document)
    {
        var index = document.IndexOf('\n', StringComparison.Ordinal);
        if (index < 0) return document.Contains('\r', StringComparison.Ordinal) ? "\r" : Environment.NewLine;
        return index > 0 && document[index - 1] == '\r' ? "\r\n" : "\n";
    }

    /// <summary>The lines of <paramref name="text"/>, split at any of \r\n, \n and \r. A final line break leaves an empty last line.</summary>
    public static List<string> SplitLines(string text)
    {
        var lines = new List<string>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] is not ('\r' or '\n')) continue;
            lines.Add(text[start..i]);
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
            start = i + 1;
        }
        lines.Add(text[start..]);
        return lines;
    }

    /// <summary>Every line break in <paramref name="text"/> made <paramref name="newline"/>, as the editor's own paste does.</summary>
    public static string NormalizeNewLines(string text, string newline) =>
        text.AsSpan().IndexOfAny('\r', '\n') < 0 ? text : string.Join(newline, SplitLines(text));

    /// <summary>The spaces and tabs that start the line holding <paramref name="offset"/>.</summary>
    public static string Indentation(string document, int offset)
    {
        offset = Math.Clamp(offset, 0, document.Length);
        var start = LineStart(document, offset);
        var end = start;
        while (end < document.Length && document[end] is ' ' or '\t') end++;
        return document[start..end];
    }

    /// <summary>
    /// Text of several lines, laid out to go in at the caret: line breaks made the document's, and every line after the
    /// first starting with the caret line's indentation (empty lines stay empty).
    /// </summary>
    public static string IndentFollowingLines(string text, string indentation, string newline)
    {
        var lines = SplitLines(text);
        if (lines.Count == 1) return text;
        var builder = new StringBuilder(text.Length + lines.Count * (indentation.Length + newline.Length)).Append(lines[0]);
        for (var i = 1; i < lines.Count; i++) builder.Append(newline).Append(lines[i].Length == 0 ? "" : indentation).Append(lines[i]);
        return builder.ToString();
    }

    /// <summary>The text replaces the selection, or goes in at the caret when nothing is selected; the caret ends after it.</summary>
    public static PasteAsPlan Plain(string document, int selectionStart, int selectionLength, int caret, string text)
    {
        var (start, length) = Clamp(document, selectionStart, selectionLength, caret);
        return new([new(start, length, text)], start + text.Length);
    }

    /// <summary>
    /// How a remembered copy pastes, as Ctrl+V would have pasted it. Null when a column copy meets a selection, which
    /// would need the selection removed and the column laid out on what is left; the caller says to clear it.
    /// </summary>
    public static PasteAsPlan? Paste(string document, int selectionStart, int selectionLength, int caret, ClipboardHistoryEntry entry, int tabSize = 4)
    {
        var newline = NewLine(document);
        var text = NormalizeNewLines(entry.Text, newline);
        var (start, length) = Clamp(document, selectionStart, selectionLength, caret);
        return entry.Shape switch
        {
            // With a selection the editor pastes a whole line over the selection like any text.
            // The document's last line is copied without a line break; it still goes in as a line of its own.
            ClipboardHistoryShape.WholeLine when length == 0 => WholeLine(document, start, text.EndsWith('\n') || text.EndsWith('\r') ? text : text + newline),
            ClipboardHistoryShape.Rectangular => length == 0 ? Rectangular(document, start, text, tabSize, newline) : null,
            _ => new([new(start, length, text)], start + text.Length),
        };
    }

    /// <summary>A copied whole line goes in at the start of the caret's line, pushing it down; the caret keeps its place in that line.</summary>
    public static PasteAsPlan WholeLine(string document, int caret, string text)
    {
        caret = Math.Clamp(caret, 0, document.Length);
        return new([new(LineStart(document, caret), 0, text)], caret + text.Length);
    }

    /// <summary>
    /// A column copy: line i goes in on the caret's line plus i, at the caret's visual column (tabs count to the next
    /// multiple of <paramref name="tabSize"/>). Lines too short are padded with spaces; lines missing at the end of the
    /// document are added. The caret ends after the last line pasted.
    /// </summary>
    public static PasteAsPlan Rectangular(string document, int caret, string text, int tabSize, string newline)
    {
        caret = Math.Clamp(caret, 0, document.Length);
        tabSize = Math.Max(1, tabSize);
        var lines = SplitLines(text);
        if (lines.Count > 1 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        var lineStart = LineStart(document, caret);
        var column = VisualColumn(document, lineStart, caret, tabSize);
        var edits = new List<TextReplacement>();
        var appended = new StringBuilder();
        var position = lineStart;
        var delta = 0;
        var newCaret = caret;
        for (var i = 0; i < lines.Count; i++)
        {
            if (position < 0)
            {
                // Past the end of the document: new lines, indented to the column.
                appended.Append(newline).Append(' ', column).Append(lines[i]);
                newCaret = document.Length + delta + appended.Length;
                continue;
            }
            var end = LineEnd(document, position);
            var (offset, reached) = OffsetAtColumn(document, position, end, column, tabSize);
            var insert = new string(' ', Math.Max(0, column - reached)) + lines[i];
            edits.Add(new(offset, 0, insert));
            delta += insert.Length;
            newCaret = offset + delta;
            position = NextLineStart(document, end);
        }
        // When the last line's text also goes in at the document's end, the added lines join that edit: two insertions at
        // one offset would go in in the wrong order.
        if (appended.Length > 0 && edits.Count > 0 && edits[^1] is { Start: var last, Length: 0 } tail && last == document.Length) edits[^1] = tail with { Text = tail.Text + appended };
        else if (appended.Length > 0) edits.Add(new(document.Length, 0, appended.ToString()));
        return new(edits, newCaret);
    }

    /// <summary>
    /// Adds <c>using</c> directives the document lacks for <paramref name="namespaces"/>, after its last top-level
    /// <c>using</c>, or at the top with a blank line after them when it has none. Null when nothing is missing.
    /// </summary>
    public static TextReplacement? Usings(string document, IEnumerable<string> namespaces)
    {
        var newline = NewLine(document);
        var present = new HashSet<string>(StringComparer.Ordinal);
        var insertAt = -1;
        // Usings inside #if … #endif count for one build only: they are not taken as present, and nothing goes in among them.
        var conditional = 0;
        for (var start = 0; start < document.Length;)
        {
            var end = LineEnd(document, start);
            var line = document.AsSpan(start, end - start).Trim();
            var next = NextLineStart(document, end);
            if (line.StartsWith('#'))
            {
                var directive = line[1..].TrimStart();
                if (directive.StartsWith("if", StringComparison.Ordinal) && (directive.Length == 2 || !char.IsLetterOrDigit(directive[2]))) conditional++;
                else if (directive.StartsWith("endif", StringComparison.Ordinal) && conditional > 0) conditional--;
            }
            else if (line.StartsWith("using ", StringComparison.Ordinal) && line.EndsWith(';') && !line.Contains('(') && !line.Contains('='))
            {
                if (conditional == 0)
                {
                    present.Add(line[6..^1].Trim().ToString());
                    insertAt = next < 0 ? document.Length : next;
                }
            }
            else if (!(line.IsEmpty || line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith("global using ", StringComparison.Ordinal))) break;
            if (next < 0) break;
            start = next;
        }
        var missing = namespaces.Where(name => !present.Contains(name)).Distinct(StringComparer.Ordinal).ToList();
        if (missing.Count == 0) return null;
        var block = string.Concat(missing.Select(name => "using " + name + ";" + newline));
        if (insertAt < 0) return new(0, 0, block + newline);
        // The last using may end the document without a line break.
        return insertAt == document.Length && document.Length > 0 && document[^1] is not ('\n' or '\r') ? new(insertAt, 0, newline + block.TrimEnd('\r', '\n')) : new(insertAt, 0, block);
    }

    /// <summary>
    /// A plan with another edit made in the same step, such as a <c>using</c> added at the top. The other edit must not
    /// overlap the plan's; if it sits at or before the plan's first edit the caret moves along with the text.
    /// </summary>
    public static PasteAsPlan With(PasteAsPlan plan, TextReplacement extra)
    {
        var first = plan.Edits.Min(edit => edit.Start);
        if (plan.Edits.Any(edit => extra.Start > edit.Start && extra.Start < edit.Start + edit.Length)) return plan;
        if (extra.Start == first)
        {
            // Two insertions at one place would have no defined order: the extra text goes first, in the same edit.
            var edits = plan.Edits.Select(edit => edit.Start == first ? edit with { Text = extra.Text + edit.Text } : edit).ToList();
            return new(edits, plan.Caret + extra.Text.Length);
        }
        var shift = extra.Start < first ? extra.Text.Length - extra.Length : 0;
        return new([.. plan.Edits, extra], plan.Caret + shift);
    }

    private static (int Start, int Length) Clamp(string document, int selectionStart, int selectionLength, int caret)
    {
        if (selectionLength <= 0) return (Math.Clamp(caret, 0, document.Length), 0);
        var start = Math.Clamp(selectionStart, 0, document.Length);
        return (start, Math.Clamp(selectionLength, 0, document.Length - start));
    }

    private static int LineStart(string document, int offset)
    {
        var start = offset;
        while (start > 0 && document[start - 1] is not ('\n' or '\r')) start--;
        return start;
    }

    private static int LineEnd(string document, int start)
    {
        var end = start;
        while (end < document.Length && document[end] is not ('\n' or '\r')) end++;
        return end;
    }

    // The start of the line after the one ending at end, or -1 when that was the last line.
    private static int NextLineStart(string document, int end)
    {
        if (end >= document.Length) return -1;
        return document[end] == '\r' && end + 1 < document.Length && document[end + 1] == '\n' ? end + 2 : end + 1;
    }

    private static int VisualColumn(string document, int lineStart, int offset, int tabSize)
    {
        var column = 0;
        for (var i = lineStart; i < offset; i++) column = document[i] == '\t' ? (column / tabSize + 1) * tabSize : column + 1;
        return column;
    }

    // The offset in the line where the visual column is reached, or the line's end and the column there when it is shorter.
    private static (int Offset, int Reached) OffsetAtColumn(string document, int start, int end, int column, int tabSize)
    {
        var current = 0;
        for (var i = start; i < end; i++)
        {
            if (current >= column) return (i, current);
            var next = document[i] == '\t' ? (current / tabSize + 1) * tabSize : current + 1;
            // A tab that spans the column: the text goes after it, as the editor places a caret there.
            if (next > column) return (i + 1, next);
            current = next;
        }
        return (end, Math.Min(current, column));
    }
}
