using System.Globalization;

namespace WpfStudio.Core.Text;

/// <summary>
/// A place "go to line" leads to, one-based. <paramref name="Clamped"/> says the line that was asked for does not exist,
/// and this is the nearest one that does.
/// </summary>
public readonly record struct LineTarget(int Line, int Column = 1, bool Clamped = false)
{
    /// <summary>
    /// What was typed as a place in a file of <paramref name="lineCount"/> lines: <c>120</c>, <c>120:8</c> or <c>120,8</c>
    /// for a line and a column, and <c>+5</c> or <c>-5</c> for so many lines from <paramref name="currentLine"/>. Null
    /// while it is not a place yet, as with nothing typed or a lone sign.
    /// </summary>
    public static LineTarget? Parse(string? text, int currentLine, int lineCount)
    {
        text = text?.Trim() ?? "";
        if (text.Length == 0 || lineCount < 1) return null;
        int split = text.IndexOfAny([':', ',']);
        var linePart = (split < 0 ? text : text[..split]).Trim();
        var columnPart = split < 0 ? "" : text[(split + 1)..].Trim();
        bool relative = linePart.StartsWith('+') || linePart.StartsWith('-');
        if (!Number(relative ? linePart[1..] : linePart, out int number)) return null;
        int column = 1;
        // A column still being typed, as in "120:", is the line's start.
        if (columnPart.Length > 0 && !Number(columnPart, out column)) return null;
        long line = relative ? currentLine + (linePart[0] == '-' ? -(long)number : number) : number;
        int clamped = (int)Math.Clamp(line, 1, lineCount);
        return new(clamped, Math.Max(1, column), clamped != line);
    }

    private static bool Number(string text, out int value)
    {
        value = 0;
        return text.Length is > 0 and <= 9 && text.All(char.IsAsciiDigit) && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>
    /// Splits <c>Order.cs:120</c> or <c>Order.cs:120:8</c> into the file that was meant and the place in it. Null when
    /// the text names no line, which leaves a drive letter's colon alone. A colon with its number still to come, as in
    /// <c>Order.cs:</c>, is the file with line 0: no place yet.
    /// </summary>
    public static (string File, int Line, int Column)? SplitFile(string? query)
    {
        query = query?.Trim() ?? "";
        int last = query.LastIndexOf(':');
        if (last <= 0) return null;
        if (last == query.Length - 1)
        {
            var before = query[..last].Trim();
            if (before.Length == 0 || before.EndsWith(':')) return null;
            // "Order.cs:120:" has its line already, and a column still to come.
            return SplitFile(before) is { Line: > 0 } place ? place : (before, 0, 1);
        }
        if (!Number(query[(last + 1)..].Trim(), out int second)) return null;
        int first = query.LastIndexOf(':', last - 1);
        // Two numbers are a line and a column; one is a line.
        if (first > 0 && Number(query[(first + 1)..last].Trim(), out int line) && query[..first].Trim() is { Length: > 0 } file)
            return (file, Math.Max(1, line), Math.Max(1, second));
        return query[..last].Trim() is { Length: > 0 } name ? (name, Math.Max(1, second), 1) : null;
    }

    /// <summary>How many lines a text has. An empty text is one empty line, and a final line break begins a last, empty line.</summary>
    public static int CountLines(string text) => text.AsSpan().Count('\n') + 1;

    /// <summary>
    /// The offset of this place in <paramref name="text"/>. A line past the end is the last line, and a column past the
    /// end of its line is that line's end, so the caret never lands in the next line.
    /// </summary>
    public int OffsetIn(string text)
    {
        int start = 0;
        for (int line = 1; line < Line; line++)
        {
            int next = text.IndexOf('\n', start);
            if (next < 0) break;
            start = next + 1;
        }
        int end = text.IndexOf('\n', start);
        if (end < 0) end = text.Length;
        if (end > start && text[end - 1] == '\r') end--;
        return Math.Min(end, start + Math.Max(0, Column - 1));
    }
}
