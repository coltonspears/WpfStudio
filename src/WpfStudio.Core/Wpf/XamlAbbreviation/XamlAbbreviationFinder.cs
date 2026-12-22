namespace WpfStudio.Core.Wpf.XamlAbbreviation;

/// <summary>Where the abbreviation that ends at the caret starts, and the markup to wrap when there is no selection.</summary>
public static class XamlAbbreviationFinder
{
    // An abbreviation is typed on one line; looking further back than this would only find something that is not one.
    private const int MaximumScan = XamlAbbreviationParser.MaximumLength;

    /// <summary>
    /// The abbreviation that ends at <paramref name="caret"/>: back to the first white space, or to the end of a tag
    /// (<c>&lt;Grid&gt;sp&gt;btn</c> gives <c>sp&gt;btn</c>), whichever is nearer. White space and <c>&gt;</c> inside
    /// <c>[ ]</c>, <c>{ }</c>, <c>( )</c> or quotes are part of it. Null when there is nothing before the caret.
    /// </summary>
    public static (int Start, int Length)? Find(string text, int caret)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (caret <= 0 || caret > text.Length) return null;
        int limit = Math.Max(0, caret - MaximumScan), start = caret, depth = 0;
        bool inMarkup = false;
        // Backwards to white space outside brackets. A quote is only a quote inside [ ], where attribute values are.
        for (int i = caret - 1; i >= limit; i--)
        {
            char c = text[i];
            if (c is '\n' or '\r') break;
            if (c is ']' or '}' or ')') depth++;
            else if (c is '[' or '{' or '(')
            {
                if (depth > 0) depth--;
            }
            else if (c is '"' or '\'' && depth > 0)
            {
                int open = text.LastIndexOf(c, i - 1 < limit ? i : i - 1, i - limit);
                if (open >= limit && open < i) i = open;
            }
            // Outside brackets an abbreviation has no white space, quotes or '=': those belong to the markup before it.
            else if (depth == 0 && (char.IsWhiteSpace(c) || c is '"' or '\'' or '='))
            {
                inMarkup = !char.IsWhiteSpace(c);
                break;
            }
            start = i;
        }
        // What is left of a tag or comment that the scan stopped in: <Button Content="Save">sp, <Button Content="Save" />sp, <!-- note -->sp.
        int tail = Array.Find(TagTails, end => string.CompareOrdinal(text, start, end, 0, end.Length) == 0 && start + end.Length <= caret)?.Length ?? 0;
        // After a quote or '=' with no tag end, the caret is in an attribute, where no abbreviation is.
        if (tail == 0 && inMarkup) return null;
        start += tail;
        // Forwards from there: a tag ends what came before the abbreviation, whatever is in it.
        depth = 0;
        for (int i = start; i < caret; i++)
        {
            char c = text[i];
            if (c is '[' or '{' or '(') depth++;
            else if (c is ']' or '}' or ')')
            {
                if (depth > 0) depth--;
            }
            else if (c is '"' or '\'' && depth > 0)
            {
                int close = text.IndexOf(c, i + 1, caret - i - 1);
                if (close >= 0) i = close;
            }
            else if (c == '<' && depth == 0 && i + 1 < caret && (char.IsLetter(text[i + 1]) || text[i + 1] is '/' or '!' or '?' or '_'))
            {
                int end = TagEnd(text, i, caret);
                if (end < 0) return null; // The caret is inside a tag.
                i = end;
                start = end + 1;
            }
        }
        return start < caret ? (start, caret - start) : null;
    }

    private static readonly string[] TagTails = ["-->", "?>", "/>", ">"];

    /// <summary>The '&gt;' that ends the tag starting at <paramref name="open"/>, before <paramref name="limit"/>; -1 when it does not end there.</summary>
    private static int TagEnd(string text, int open, int limit)
    {
        if (string.CompareOrdinal(text, open, "<!--", 0, 4) == 0)
        {
            int close = text.IndexOf("-->", open + 4, limit - open - 4, StringComparison.Ordinal);
            return close < 0 ? -1 : close + 2;
        }
        for (int i = open + 1; i < limit; i++)
        {
            if (text[i] is '"' or '\'')
            {
                int close = text.IndexOf(text[i], i + 1, limit - i - 1);
                if (close < 0) return -1;
                i = close;
            }
            else if (text[i] == '>') return i;
        }
        return -1;
    }

    /// <summary>
    /// The element at <paramref name="offset"/>, from its start tag to the end of its end tag: the innermost one whose tags
    /// or content hold the offset. An offset in the white space at the start of a line counts as the first thing on it.
    /// </summary>
    public static (int Start, int Length)? ElementAt(string text, int offset)
    {
        ArgumentNullException.ThrowIfNull(text);
        offset = Math.Clamp(offset, 0, text.Length);
        int lineStart = offset == 0 ? 0 : text.LastIndexOf('\n', offset - 1) + 1, first = lineStart;
        while (first < text.Length && text[first] is ' ' or '\t') first++;
        if (offset < first) offset = first;

        var open = new Stack<(string Name, int Start)>();
        // Elements on one line touch: the end of one is the start of the next. The one that holds the offset (half-open)
        // wins when it starts there; otherwise one that ends exactly at the offset, just before the caret, is nearer.
        (int Start, int Length)? best = null, endingHere = null;
        void Consider(int start, int end)
        {
            if (start <= offset && offset < end)
            {
                if (best is null || end - start < best.Value.Length) best = (start, end - start);
            }
            else if (end == offset && (endingHere is null || end - start < endingHere.Value.Length)) endingHere = (start, end - start);
        }
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '<') continue;
            if (string.CompareOrdinal(text, i, "<!--", 0, 4) == 0)
            {
                int close = text.IndexOf("-->", i + 4, StringComparison.Ordinal);
                if (close < 0) break;
                i = close + 2;
                continue;
            }
            if (string.CompareOrdinal(text, i, "<![CDATA[", 0, 9) == 0)
            {
                int close = text.IndexOf("]]>", i + 9, StringComparison.Ordinal);
                if (close < 0) break;
                i = close + 2;
                continue;
            }
            if (i + 1 < text.Length && text[i + 1] is '?' or '!')
            {
                int close = text.IndexOf('>', i + 1);
                if (close < 0) break;
                i = close;
                continue;
            }
            int end = TagEnd(text, i, text.Length);
            if (end < 0) break;
            bool closing = i + 1 < text.Length && text[i + 1] == '/';
            int nameStart = closing ? i + 2 : i + 1, nameEnd = nameStart;
            while (nameEnd < end && !char.IsWhiteSpace(text[nameEnd]) && text[nameEnd] is not ('/' or '>')) nameEnd++;
            var name = text[nameStart..nameEnd];
            if (closing)
            {
                // An end tag closes the nearest start tag of its name; anything left open inside it is not well formed and ends with it.
                while (open.Count > 0)
                {
                    var (openName, openStart) = open.Pop();
                    if (openName == name)
                    {
                        Consider(openStart, end + 1);
                        break;
                    }
                }
            }
            else if (text[end - 1] == '/') Consider(i, end + 1);
            else open.Push((name, i));
            i = end;
        }
        return best is { } holding && (holding.Start == offset || endingHere is null) ? holding : endingHere ?? best;
    }

    /// <summary>The selection without the white space around it, or null when nothing but white space is selected.</summary>
    public static (int Start, int Length)? Trim(string text, int start, int length)
    {
        ArgumentNullException.ThrowIfNull(text);
        start = Math.Clamp(start, 0, text.Length);
        int end = Math.Clamp(start + length, start, text.Length);
        while (start < end && char.IsWhiteSpace(text[start])) start++;
        while (end > start && char.IsWhiteSpace(text[end - 1])) end--;
        return end > start ? (start, end - start) : null;
    }

    /// <summary>The white space at the start of the line that holds <paramref name="offset"/>.</summary>
    public static string LineIndentation(string text, int offset)
    {
        ArgumentNullException.ThrowIfNull(text);
        offset = Math.Clamp(offset, 0, text.Length);
        int start = offset == 0 ? 0 : text.LastIndexOf('\n', offset - 1) + 1, end = start;
        while (end < text.Length && text[end] is ' ' or '\t') end++;
        return text[start..end];
    }

    /// <summary>
    /// The lines of the markup from <paramref name="start"/> for <paramref name="length"/> characters, ready to go inside a
    /// wrapper: the first as it is, and the others without the indentation they share with the line the markup starts on,
    /// so that they keep their places relative to it.
    /// </summary>
    public static IReadOnlyList<string> ContentLines(string text, int start, int length)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = text.Substring(start, length).Split('\n').Select(line => line.TrimEnd('\r')).ToArray();
        string common = LineIndentation(text, start);
        foreach (var line in lines.Skip(1).Where(line => line.Trim().Length > 0))
        {
            int shared = 0;
            while (shared < common.Length && shared < line.Length && line[shared] == common[shared]) shared++;
            common = common[..shared];
        }
        for (int i = 1; i < lines.Length; i++) lines[i] = lines[i].Trim().Length == 0 ? "" : lines[i][common.Length..];
        return lines;
    }
}
