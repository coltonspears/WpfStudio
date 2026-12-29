namespace WpfStudio.Core.Text;

/// <summary>Where a tag's name stands in the text.</summary>
public readonly record struct TagName(int Start, int Length)
{
    public int End => Start + Length;
}

/// <summary>Finds the names of the two tags of one element. Text that is being written is often not well formed: then there is no pair.</summary>
public static class XamlTagPairs
{
    public static bool IsNamePart(char character) => char.IsLetterOrDigit(character) || character is '_' or '-' or '.' or ':';

    /// <summary>The name of the tag at <paramref name="offset"/> and of the element's other tag, when both are the same name now.</summary>
    public static (TagName Own, TagName Partner)? At(string text, int offset)
    {
        if (NameAt(text, offset) is not { Length: > 0 } own) return null;
        var isEnd = text[own.Start - 1] == '/';
        var partner = isEnd ? StartOf(text, own) : EndOf(text, own);
        return partner is { } found && NameOf(text, own).SequenceEqual(NameOf(text, found)) ? (own, found) : null;
    }

    private static ReadOnlySpan<char> NameOf(string text, TagName name) => text.AsSpan(name.Start, name.Length);

    /// <summary>The name around an offset, right behind <c>&lt;</c> or <c>&lt;/</c>.</summary>
    private static TagName? NameAt(string text, int offset)
    {
        if (offset < 0 || offset > text.Length) return null;
        var start = offset;
        while (start > 0 && IsNamePart(text[start - 1])) start--;
        var end = offset;
        while (end < text.Length && IsNamePart(text[end])) end++;
        var isTag = start > 0 && text[start - 1] == '<' || start > 1 && text[start - 1] == '/' && text[start - 2] == '<';
        return isTag ? new(start, end - start) : null;
    }

    private static TagName? EndOf(string text, TagName own)
    {
        if (Read(text, own.Start - 1) is not { Kind: TagKind.Start } tag) return null;
        var open = new Stack<TagName>();
        for (var at = tag.End; Next(text, at) is { } next; at = next.End)
        {
            if (next.Kind == TagKind.Broken) return null;
            if (next.Kind == TagKind.Start) open.Push(next.Name);
            if (next.Kind != TagKind.End) continue;
            if (open.Count == 0) return next.Name;
            if (!NameOf(text, open.Pop()).SequenceEqual(NameOf(text, next.Name))) return null;
        }
        return null;
    }

    private static TagName? StartOf(string text, TagName own)
    {
        var open = new Stack<TagName>();
        for (var at = 0; Next(text, at) is { } next; at = next.End)
        {
            if (next.Kind == TagKind.Broken) return null;
            if (next.Kind == TagKind.Start) open.Push(next.Name);
            if (next.Kind != TagKind.End) continue;
            if (open.Count == 0) return null;
            var start = open.Pop();
            if (next.Name.Start == own.Start) return start;
            if (!NameOf(text, start).SequenceEqual(NameOf(text, next.Name))) return null;
        }
        return null;
    }

    private enum TagKind
    {
        Start,
        End,
        Empty,
        Other,
        Broken
    }

    private readonly record struct Tag(TagKind Kind, TagName Name, int End);

    private static Tag? Next(string text, int from)
    {
        var at = text.IndexOf('<', from);
        return at < 0 ? null : Read(text, at);
    }

    /// <summary>The tag, comment or instruction that begins at a <c>&lt;</c>.</summary>
    private static Tag Read(string text, int at)
    {
        if (text.AsSpan(at).StartsWith("<!--")) return Through(text, at, "-->");
        if (text.AsSpan(at).StartsWith("<![CDATA[")) return Through(text, at, "]]>");
        if (text.AsSpan(at).StartsWith("<?")) return Through(text, at, "?>");
        var isEnd = at + 1 < text.Length && text[at + 1] == '/';
        var start = at + (isEnd ? 2 : 1);
        var end = start;
        while (end < text.Length && IsNamePart(text[end])) end++;
        var name = new TagName(start, end - start);
        for (var index = end; index < text.Length; index++)
        {
            switch (text[index])
            {
                case '"' or '\'':
                    index = text.IndexOf(text[index], index + 1);
                    if (index < 0) return new(TagKind.Broken, name, text.Length);
                    break;
                // Its own bracket is still to be written.
                case '<':
                    return new(TagKind.Broken, name, index);
                case '>':
                    return new(isEnd ? TagKind.End : text[index - 1] == '/' ? TagKind.Empty : TagKind.Start, name, index + 1);
            }
        }
        return new(TagKind.Broken, name, text.Length);
    }

    private static Tag Through(string text, int at, string end)
    {
        var close = text.IndexOf(end, at, StringComparison.Ordinal);
        return new(TagKind.Other, default, close < 0 ? text.Length : close + end.Length);
    }
}
