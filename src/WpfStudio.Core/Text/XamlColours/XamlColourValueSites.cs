namespace WpfStudio.Core.Text.XamlColours;

/// <summary>Where a value sits in XAML: an attribute's value, or the text between an element's start and end tags.</summary>
public enum XamlValueSiteKind { Attribute, Content }

/// <summary>
/// A value in XAML and what it sets. <paramref name="Property"/> is the attribute's name (for a <c>Setter</c>'s <c>Value</c>, the
/// name in its <c>Property</c>), or for content the element's own name, so <c>&lt;Border.Background&gt;</c> reads as that property.
/// <paramref name="Start"/> and <paramref name="Length"/> cover the value without its quotes or surrounding white space.
/// </summary>
public readonly record struct XamlValueSite(XamlValueSiteKind Kind, string Element, string Property, int Start, int Length)
{
    /// <summary>The name after any prefix and owner type: <c>TextElement.Foreground</c> and <c>d:Background</c> read as Foreground and Background.</summary>
    public string LocalProperty => Local(Property);
    public string LocalElement => Local(Element);

    internal static string Local(string name)
    {
        int cut = Math.Max(name.LastIndexOf(':'), name.LastIndexOf('.'));
        return cut < 0 ? name : name[(cut + 1)..];
    }
}

/// <summary>
/// A forgiving reader of XAML text that finds attribute values and element content without building a tree, so it works on text
/// being typed. Comments, CDATA sections, processing instructions and end tags are skipped. It reads from the start of the text,
/// because only that tells whether a position is inside a comment or a tag, and reports only the values that overlap a range.
/// </summary>
public static class XamlColourValueSites
{
    /// <summary>The values overlapping [<paramref name="from"/>, <paramref name="to"/>), in text order.</summary>
    public static List<XamlValueSite> Find(string text, int from, int to, CancellationToken token = default)
    {
        var sites = new List<XamlValueSite>();
        to = Math.Min(to, text.Length);
        int position = 0, steps = 0;
        while (position < to)
        {
            if ((++steps & 0x3FF) == 0) token.ThrowIfCancellationRequested();
            int open = text.IndexOf('<', position);
            if (open < 0 || open >= to) break;
            if (Skip(text, open) is { } after)
            {
                position = after;
                continue;
            }
            var tag = ReadTag(text, open);
            if (tag.End > from) AddTagSites(text, tag, sites, from, to);
            position = tag.End;
            if (!tag.SelfClosing && tag.End < text.Length)
            {
                int contentEnd = text.IndexOf('<', tag.End);
                if (contentEnd < 0) contentEnd = text.Length;
                var (start, length) = Trimmed(text, tag.End, contentEnd);
                if (length > 0 && start < to && start + length > from) sites.Add(new(XamlValueSiteKind.Content, tag.Name, tag.Name, start, length));
                position = contentEnd;
            }
        }
        return sites;
    }

    /// <summary>The value containing <paramref name="offset"/> (its end included, as a caret just after it is still in it).</summary>
    public static XamlValueSite? At(string text, int offset, CancellationToken token = default)
    {
        foreach (var site in Find(text, Math.Max(0, offset - 1), Math.Min(text.Length, offset + 1), token))
            if (offset >= site.Start && offset <= site.Start + site.Length) return site;
        return null;
    }

    /// <summary>
    /// For each of <paramref name="offsets"/> (in ascending order), the elements open there, outermost first, as name and the offset of
    /// their '&lt;'. An offset inside a start tag does not count that tag as open. One pass over the text answers all of them.
    /// </summary>
    public static List<(string Name, int Start)[]> OpenElements(string text, IReadOnlyList<int> offsets, CancellationToken token = default)
    {
        var result = new List<(string Name, int Start)[]>(offsets.Count);
        var stack = new List<(string Name, int Start)>();
        int position = 0, next = 0, steps = 0;
        void Answer(int below)
        {
            while (next < offsets.Count && offsets[next] < below)
            {
                result.Add([.. stack]);
                next++;
            }
        }
        while (next < offsets.Count && position < text.Length)
        {
            if ((++steps & 0x3FF) == 0) token.ThrowIfCancellationRequested();
            int open = text.IndexOf('<', position);
            if (open < 0) break;
            Answer(open + 1);
            if (Skip(text, open) is { } after)
            {
                if (string.CompareOrdinal(text, open, "</", 0, 2) == 0)
                {
                    int end = open + 2;
                    while (end < text.Length && !char.IsWhiteSpace(text[end]) && text[end] != '>') end++;
                    string name = text[(open + 2)..end];
                    int match = stack.FindLastIndex(element => element.Name == name);
                    if (match >= 0) stack.RemoveRange(match, stack.Count - match);
                }
                Answer(after);
                position = after;
                continue;
            }
            var tag = ReadTag(text, open);
            Answer(tag.End);
            if (!tag.SelfClosing) stack.Add((tag.Name, open));
            position = Math.Max(tag.End, open + 1);
        }
        Answer(int.MaxValue);
        return result;
    }

    /// <summary>A start tag: its name, attributes (name, value start, value length) and where it ends.</summary>
    public sealed record XamlColourTag(string Name, IReadOnlyList<(string Name, int Start, int Length)> Attributes, int End, bool SelfClosing);

    /// <summary>Reads the start tag at <paramref name="open"/> (a '&lt;'). An unfinished tag ends where the text ends.</summary>
    public static XamlColourTag ReadTag(string text, int open)
    {
        int index = open + 1, n = text.Length;
        int nameStart = index;
        while (index < n && !char.IsWhiteSpace(text[index]) && text[index] is not ('>' or '/' or '<')) index++;
        string name = text[nameStart..index];
        var attributes = new List<(string, int, int)>();
        while (index < n)
        {
            while (index < n && char.IsWhiteSpace(text[index])) index++;
            if (index >= n) break;
            char c = text[index];
            if (c == '>') return new(name, attributes, index + 1, false);
            if (c == '/' && index + 1 < n && text[index + 1] == '>') return new(name, attributes, index + 2, true);
            if (c == '<') return new(name, attributes, index, true); // An unfinished tag: the next one starts here.
            int attributeStart = index;
            while (index < n && !char.IsWhiteSpace(text[index]) && text[index] is not ('=' or '>' or '<' or '/')) index++;
            if (index == attributeStart)
            {
                index++;
                continue;
            }
            string attribute = text[attributeStart..index];
            while (index < n && char.IsWhiteSpace(text[index])) index++;
            if (index >= n || text[index] != '=') continue;
            index++;
            while (index < n && char.IsWhiteSpace(text[index])) index++;
            if (index >= n || text[index] is not ('"' or '\'')) continue;
            char quote = text[index];
            int valueStart = index + 1, close = text.IndexOf(quote, valueStart);
            if (close < 0)
            {
                attributes.Add((attribute, valueStart, n - valueStart));
                return new(name, attributes, n, true);
            }
            attributes.Add((attribute, valueStart, close - valueStart));
            index = close + 1;
        }
        return new(name, attributes, n, true);
    }

    private static void AddTagSites(string text, XamlColourTag tag, List<XamlValueSite> sites, int from, int to)
    {
        // A setter's Value sets the property its Property attribute names, which may come before or after it.
        string? setterProperty = null;
        if (XamlValueSite.Local(tag.Name) == "Setter")
            foreach (var (name, start, length) in tag.Attributes)
                if (name == "Property")
                {
                    var (at, count) = Trimmed(text, start, start + length);
                    setterProperty = text.Substring(at, count);
                }
        foreach (var (name, start, length) in tag.Attributes)
        {
            var (at, count) = Trimmed(text, start, start + length);
            if (at >= to || at + count < from || count == 0) continue;
            if (name.StartsWith("xmlns", StringComparison.Ordinal)) continue;
            sites.Add(new(XamlValueSiteKind.Attribute, tag.Name, name == "Value" && setterProperty is { Length: > 0 } ? setterProperty : name, at, count));
        }
    }

    private static int? Skip(string text, int open)
    {
        static int After(string text, int from, string end)
        {
            int at = text.IndexOf(end, from, StringComparison.Ordinal);
            return at < 0 ? text.Length : at + end.Length;
        }
        if (string.CompareOrdinal(text, open, "<!--", 0, 4) == 0) return After(text, open + 4, "-->");
        if (string.CompareOrdinal(text, open, "<![CDATA[", 0, 9) == 0) return After(text, open + 9, "]]>");
        if (string.CompareOrdinal(text, open, "<?", 0, 2) == 0) return After(text, open + 2, "?>");
        if (string.CompareOrdinal(text, open, "<!", 0, 2) == 0 || string.CompareOrdinal(text, open, "</", 0, 2) == 0) return After(text, open + 2, ">");
        return null;
    }

    private static (int Start, int Length) Trimmed(string text, int start, int end)
    {
        while (start < end && char.IsWhiteSpace(text[start])) start++;
        while (end > start && char.IsWhiteSpace(text[end - 1])) end--;
        return (start, end - start);
    }
}
