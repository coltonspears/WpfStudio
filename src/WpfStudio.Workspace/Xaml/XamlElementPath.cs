namespace WpfStudio.Workspace.Xaml;

/// <summary>
/// An element as the XAML navigation bar shows it: its tag name as written, then what tells it from its siblings. <paramref name="Label"/>
/// is <c>#Name</c> for an element with an <c>x:Name</c> or <c>Name</c>, otherwise <c>[Header=Build]</c> for the first of its
/// <c>Header</c>, <c>Content</c>, <c>Text</c> and <c>x:Key</c>, or null. <paramref name="Start"/> is its <c>&lt;</c> and
/// <paramref name="StartTagEnd"/> the end of its start tag.
/// </summary>
public sealed record XamlPathElement(string Name, string? Label, int Start, int StartTagEnd)
{
    public string Display => Label is null ? Name : Name + Label;
}

/// <summary>
/// An element around the caret, outermost first, with the elements directly inside it. A caret on an element's <c>&lt;</c> or after
/// its end is in the element around it.
/// </summary>
public sealed record XamlPathSegment(XamlPathElement Element, IReadOnlyList<XamlPathElement> Children);

/// <summary>
/// The elements around a position. <paramref name="IsStale"/> means the markup is not well formed at the moment, as it often is while
/// typing, and the path was read from the last text that was, with its offsets carried over into the current text.
/// </summary>
public sealed record XamlElementPath(IReadOnlyList<XamlPathSegment> Segments, bool IsStale)
{
    public static XamlElementPath Empty { get; } = new([], false);
}

/// <summary>
/// The caret's element path in one XAML file, for the bar above its editor. It reads the text only when it has changed, and keeps the
/// last well-formed reading to fall back on while an unclosed tag or quote makes the current one unreliable. Not thread-safe: one
/// caller at a time.
/// </summary>
public sealed class XamlElementPathTracker
{
    private const int MaximumChildren = 500, LongestLabel = 32;
    private string? _text;
    private IReadOnlyList<XamlSyntax.Element> _elements = [];
    private bool _wellFormed;
    private string? _goodText;
    private IReadOnlyList<XamlSyntax.Element> _goodElements = [];

    public XamlElementPath At(string text, int caret, CancellationToken token = default)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        if (!string.Equals(text, _text, StringComparison.Ordinal))
        {
            var elements = XamlSyntax.Read(text, token);
            (_text, _elements, _wellFormed) = (text, elements, elements.All(element => element.IsClosed));
            if (_wellFormed) (_goodText, _goodElements) = (text, elements);
        }
        if (_wellFormed || _goodText is null) return new(Path(_elements, text.Length, caret, offset => offset), !_wellFormed);
        // The edit that broke the markup is between the text both versions end with and the text both begin with. The end is matched
        // first: of an insertion just before a tag, the tag's "<" then belongs to what follows the edit, as it does.
        var good = _goodText;
        int limit = Math.Min(good.Length, text.Length), suffix = 0, prefix = 0;
        while (suffix < limit && good[good.Length - 1 - suffix] == text[text.Length - 1 - suffix]) suffix++;
        while (prefix < limit - suffix && good[prefix] == text[prefix]) prefix++;
        int delta = text.Length - good.Length;
        int ToGood(int offset) => offset >= text.Length - suffix ? offset - delta : offset <= prefix ? offset : WordStart(good, prefix);
        int ToCurrent(int offset) => offset >= good.Length - suffix ? offset + delta : offset <= prefix ? offset : prefix;
        return new(Path(_goodElements, good.Length, ToGood(caret), ToCurrent), true);
    }

    private static IReadOnlyList<XamlPathSegment> Path(IReadOnlyList<XamlSyntax.Element> elements, int length, int caret, Func<int, int> map)
    {
        // Elements are listed in document order, so the last one around the caret is the innermost.
        XamlSyntax.Element? innermost = null;
        foreach (var element in elements)
            if (element.Start < caret && caret < End(element, length)) innermost = element;
        var segments = new List<XamlPathSegment>();
        for (var element = innermost; element is not null; element = element.Parent)
            segments.Add(new(Describe(element, map), element.Children.Take(MaximumChildren).Select(child => Describe(child, map)).ToArray()));
        segments.Reverse();
        return segments;
    }

    // An element left open runs on to where the one around it ends, or past the end of the text, where one is typing.
    private static int End(XamlSyntax.Element element, int length) =>
        element.IsClosed ? element.End : element.Parent is { } parent ? End(parent, length) : length + 1;

    // A position inside what was edited is taken back to the start of the word it is in, which is not inside a tag that began there.
    private static int WordStart(string text, int offset)
    {
        while (offset > 0 && !char.IsWhiteSpace(text[offset - 1]) && text[offset - 1] != '>') offset--;
        return offset;
    }

    private static XamlPathElement Describe(XamlSyntax.Element element, Func<int, int> map) => new(element.Name, Label(element), map(element.Start), map(element.StartTagEnd));

    /// <summary>A name says the most; otherwise the attribute a reader would look for: a tab's header, a button's content, a resource's key.</summary>
    private static string? Label(XamlSyntax.Element element)
    {
        if ((element.Attribute(XamlSyntax.Language, "Name") ?? element.Attribute("Name")) is { Value.Text.Length: > 0 } name) return "#" + Shorten(name.Value.Text);
        foreach (var attribute in (ReadOnlySpan<XamlSyntax.Attribute?>)[element.Attribute("Header"), element.Attribute("Content"), element.Attribute("Text"), element.Attribute(XamlSyntax.Language, "Key")])
            if (attribute is { Value.Text.Length: > 0 }) return $"[{attribute.Name}={Shorten(attribute.Value.Text)}]";
        return null;
    }

    private static string Shorten(string value)
    {
        value = value.ReplaceLineEndings(" ").Trim();
        return value.Length <= LongestLabel ? value : value[..(LongestLabel - 1)].TrimEnd() + "…";
    }
}
