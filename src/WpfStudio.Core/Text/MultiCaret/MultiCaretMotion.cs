namespace WpfStudio.Core.Text.MultiCaret;

/// <summary>How the arrow keys, Home and End move a caret.</summary>
public enum MultiCaretMove { CharLeft, CharRight, WordLeft, WordRight, LineUp, LineDown, LineStart, LineEnd }

/// <summary>
/// Moving every caret at once, and adding a caret on the line above or below. A caret never lands between the two halves
/// of a surrogate pair or of a \r\n line break, and columns are counted as they are drawn, with tabs to the next tab stop.
/// </summary>
public static class MultiCaretMotion
{
    /// <summary>Moves every caret; with <paramref name="extend"/> each selection's anchor stays and the selection grows or shrinks.</summary>
    public static MultiCaretSet Move(IMultiCaretText text, MultiCaretSet set, MultiCaretMove move, bool extend, int tabSize)
    {
        var moved = new MultiCaretRange[set.Count];
        for (int i = 0; i < moved.Length; i++)
        {
            var range = set.Ranges[i];
            int caret;
            // Left or Right without Shift leaves a selection at its edge, as with one caret.
            if (!extend && !range.IsEmpty && move is MultiCaretMove.CharLeft) caret = range.Start;
            else if (!extend && !range.IsEmpty && move is MultiCaretMove.CharRight) caret = range.End;
            else caret = Target(text, range.Caret, move, tabSize);
            moved[i] = new(extend ? range.Anchor : caret, caret, range.Order);
        }
        return set.With(moved);
    }

    /// <summary>
    /// A caret on the line above the topmost caret, or below the bottommost one, at the same column as drawn, or at the end
    /// of that line when it is shorter. Null when there is no such line or the set is full.
    /// </summary>
    public static MultiCaretSet? AddVertical(IMultiCaretText text, MultiCaretSet set, bool up, int tabSize)
    {
        if (set.IsFull) return null;
        int from = up ? set.Ranges.Min(range => range.Caret) : set.Ranges.Max(range => range.Caret);
        var line = text.LineAt(from);
        if (text.Line(line.Number + (up ? -1 : 1)) is not { } target) return null;
        int offset = OffsetAtColumn(text, target, VisualColumn(text, line.Start, from, tabSize), tabSize);
        var added = set.Add(MultiCaretRange.At(offset, set.NextOrder));
        return added.Count == set.Count ? null : added;
    }

    private static int Target(IMultiCaretText text, int caret, MultiCaretMove move, int tabSize)
    {
        switch (move)
        {
            case MultiCaretMove.CharLeft:
                return PreviousBoundary(text, caret);
            case MultiCaretMove.CharRight:
                return NextBoundary(text, caret);
            case MultiCaretMove.WordLeft:
                return PreviousWord(text, caret);
            case MultiCaretMove.WordRight:
                return NextWord(text, caret);
            case MultiCaretMove.LineStart:
            {
                // First to the code, then to the very start, and back.
                var line = text.LineAt(caret);
                int code = line.Start;
                while (code < line.End && text[code] is ' ' or '\t') code++;
                return caret == code ? line.Start : code;
            }
            case MultiCaretMove.LineEnd:
                return text.LineAt(caret).End;
            default:
            {
                bool up = move == MultiCaretMove.LineUp;
                var line = text.LineAt(caret);
                if (text.Line(line.Number + (up ? -1 : 1)) is not { } target) return up ? line.Start : line.End;
                return OffsetAtColumn(text, target, VisualColumn(text, line.Start, caret, tabSize), tabSize);
            }
        }
    }

    /// <summary>The offset one character to the right; a surrogate pair and a \r\n line break count as one.</summary>
    public static int NextBoundary(IMultiCaretText text, int offset)
    {
        if (offset >= text.Length) return text.Length;
        char c = text[offset];
        bool pair = c == '\r' && offset + 1 < text.Length && text[offset + 1] == '\n'
            || char.IsHighSurrogate(c) && offset + 1 < text.Length && char.IsLowSurrogate(text[offset + 1]);
        return offset + (pair ? 2 : 1);
    }

    /// <summary>The offset one character to the left; a surrogate pair and a \r\n line break count as one.</summary>
    public static int PreviousBoundary(IMultiCaretText text, int offset)
    {
        if (offset <= 0) return 0;
        char c = text[offset - 1];
        bool pair = c == '\n' && offset >= 2 && text[offset - 2] == '\r'
            || char.IsLowSurrogate(c) && offset >= 2 && char.IsHighSurrogate(text[offset - 2]);
        return offset - (pair ? 2 : 1);
    }

    private enum Kind { Word, Space, Other }

    private static Kind KindOf(char c) => c is ' ' or '\t' ? Kind.Space : char.IsLetterOrDigit(c) || c == '_' ? Kind.Word : Kind.Other;

    /// <summary>Ctrl+Right: past the rest of the word or run of symbols and the spaces after it; from a line's end, to the next line.</summary>
    public static int NextWord(IMultiCaretText text, int offset)
    {
        var line = text.LineAt(offset);
        if (offset >= line.End) return line.DelimiterLength == 0 ? offset : line.EndWithDelimiter;
        int i = offset;
        var kind = KindOf(text[i]);
        if (kind != Kind.Space) while (i < line.End && KindOf(text[i]) == kind) i++;
        while (i < line.End && KindOf(text[i]) == Kind.Space) i++;
        return i;
    }

    /// <summary>Ctrl+Left: back over spaces and then the word or run of symbols before them; from a line's start, to the line before.</summary>
    public static int PreviousWord(IMultiCaretText text, int offset)
    {
        var line = text.LineAt(offset);
        if (offset <= line.Start) return PreviousBoundary(text, offset);
        int i = Math.Min(offset, line.End);
        while (i > line.Start && KindOf(text[i - 1]) == Kind.Space) i--;
        if (i > line.Start)
        {
            var kind = KindOf(text[i - 1]);
            while (i > line.Start && KindOf(text[i - 1]) == kind) i--;
        }
        return i;
    }

    /// <summary>The column an offset is drawn at, counting a tab to the next tab stop and a surrogate pair as one character.</summary>
    public static int VisualColumn(IMultiCaretText text, int lineStart, int offset, int tabSize)
    {
        tabSize = Math.Max(1, tabSize);
        int column = 0;
        for (int i = lineStart; i < offset; i++)
        {
            char c = text[i];
            if (c == '\t') column += tabSize - column % tabSize;
            else if (!(char.IsLowSurrogate(c) && i > lineStart && char.IsHighSurrogate(text[i - 1]))) column++;
        }
        return column;
    }

    /// <summary>The offset on a line drawn at a column, or before the character that covers it, or the line's end.</summary>
    public static int OffsetAtColumn(IMultiCaretText text, MultiCaretLine line, int column, int tabSize)
    {
        tabSize = Math.Max(1, tabSize);
        int i = line.Start, at = 0;
        while (i < line.End)
        {
            char c = text[i];
            int next = c == '\t' ? at + tabSize - at % tabSize : at + 1;
            if (next > column) break;
            at = next;
            i += char.IsHighSurrogate(c) && i + 1 < line.End && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
        }
        return i;
    }
}
