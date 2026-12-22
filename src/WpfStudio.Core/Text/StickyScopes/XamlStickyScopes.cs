namespace WpfStudio.Core.Text.StickyScopes;

/// <summary>
/// The scopes sticky scroll pins in XAML: every element that spans more than one line, headed by the first line of its start tag.
/// A lean pass over the markup that reads tag names and skips comments, CDATA, processing instructions and quoted values, and that
/// keeps going through markup broken while one types: a start tag cut off by the next "&lt;" still opens its element, a closing
/// tag closes the nearest open element of its name and any left open inside it, and elements still open at the end run to it.
/// </summary>
public static class XamlStickyScopes
{
    public static StickyScopeList Build(string text, CancellationToken token = default)
    {
        var lines = new LineStarts(text);
        var ranges = new List<(int, int)>();
        var open = new List<(int Start, int NameStart, int NameLength)>();
        int index = 0;
        while (index < text.Length)
        {
            token.ThrowIfCancellationRequested();
            int tag = text.IndexOf('<', index);
            if (tag < 0) break;
            var rest = text.AsSpan(tag);
            if (rest.StartsWith("<!--"))
            {
                index = After(text, "-->", tag + 4);
                continue;
            }
            if (rest.StartsWith("<![CDATA["))
            {
                index = After(text, "]]>", tag + 9);
                continue;
            }
            index = tag + 1;
            if (index >= text.Length) break;
            if (text[index] is '!' or '?')
            {
                index = After(text, ">", index + 1);
                continue;
            }
            if (text[index] == '/')
            {
                int nameStart = ++index;
                while (index < text.Length && IsName(text[index])) index++;
                var name = text.AsSpan(nameStart, index - nameStart);
                int match = open.Count - 1;
                while (match >= 0 && !text.AsSpan(open[match].NameStart, open[match].NameLength).SequenceEqual(name)) match--;
                index = After(text, ">", index);
                if (match < 0) continue; // A closing tag nothing opened: ignored, as one being typed is.
                // Elements left open inside the one closed here end where it does.
                for (int inner = open.Count - 1; inner > match; inner--) ranges.Add((lines.LineOf(open[inner].Start), lines.LineOf(Math.Max(open[inner].Start, tag - 1))));
                ranges.Add((lines.LineOf(open[match].Start), lines.LineOf(index - 1)));
                open.RemoveRange(match, open.Count - match);
                continue;
            }
            int elementName = index;
            while (index < text.Length && IsName(text[index])) index++;
            int nameLength = index - elementName;
            if (nameLength == 0) continue; // A lone "<".
            // "<" cannot appear inside a start tag, even in a quoted value; reaching one means this tag was cut off.
            int nextTag = text.IndexOf('<', index);
            if (nextTag < 0) nextTag = text.Length;
            bool selfClosing = false;
            while (index < nextTag)
            {
                char c = text[index];
                if (c == '>')
                {
                    index++;
                    break;
                }
                if (c == '/' && index + 1 < text.Length && text[index + 1] == '>')
                {
                    index += 2;
                    selfClosing = true;
                    break;
                }
                if (c is '"' or '\'')
                {
                    int close = text.IndexOf(c, index + 1, nextTag - index - 1);
                    index = close < 0 ? nextTag : close + 1;
                    continue;
                }
                index++;
            }
            if (selfClosing) ranges.Add((lines.LineOf(tag), lines.LineOf(index - 1)));
            else open.Add((tag, elementName, nameLength));
        }
        foreach (var element in open) ranges.Add((lines.LineOf(element.Start), lines.Count));
        return StickyScopeList.Build(ranges);
    }

    private static bool IsName(char c) => char.IsLetterOrDigit(c) || c is '_' or ':' or '.' or '-';

    private static int After(string text, string marker, int start)
    {
        int end = start <= text.Length ? text.IndexOf(marker, Math.Min(start, text.Length), StringComparison.Ordinal) : -1;
        return end < 0 ? text.Length : end + marker.Length;
    }
}
