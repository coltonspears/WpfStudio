using WpfStudio.Core.Formatting;

namespace WpfStudio.Core.Text;

/// <summary>
/// Finds what a save must not alter in XML and XAML: attribute values, comments, CDATA sections, processing instructions,
/// the document type declaration and the content of elements with <c>xml:space="preserve"</c>. Markup it cannot read
/// with certainty (an unclosed comment, quote or element, or mismatched tags) gives null, so nothing is trimmed.
/// </summary>
public static class XmlProtectedText
{
    public static ProtectedText? Read(string text, CancellationToken token = default)
    {
        var verbatim = new List<TextSpan>();
        var open = new Stack<(string Name, bool Preserve, int? PreserveStart)>();
        var i = 0;
        while (i < text.Length)
        {
            if ((i & 0xFFF) == 0) token.ThrowIfCancellationRequested();
            if (text[i] != '<')
            {
                i++;
                continue;
            }
            if (Enclosed(text, i, "<!--", "-->", verbatim, ref i) is { } comment)
            {
                if (!comment) return null;
                continue;
            }
            if (Enclosed(text, i, "<![CDATA[", "]]>", verbatim, ref i) is { } cdata)
            {
                if (!cdata) return null;
                continue;
            }
            if (Enclosed(text, i, "<?", "?>", verbatim, ref i) is { } instruction)
            {
                if (!instruction) return null;
                continue;
            }
            if (At(text, i, "<!"))
            {
                // A document type declaration; an internal subset can hold '>' and is not read.
                var end = text.IndexOf('>', i);
                if (end < 0 || text.IndexOf('[', i, end - i) >= 0) return null;
                verbatim.Add(new(i, end + 1));
                i = end + 1;
                continue;
            }
            if (At(text, i, "</"))
            {
                var end = text.IndexOf('>', i);
                if (end < 0 || open.Count == 0) return null;
                var name = text[(i + 2)..end].Trim();
                var (expected, _, preserveStart) = open.Pop();
                if (name != expected) return null;
                if (preserveStart is { } start) verbatim.Add(new(start, i));
                i = end + 1;
                continue;
            }
            if (StartTag(text, i, verbatim, out var tagName, out var space, out var selfClosing, out var tagEnd) is false) return null;
            bool parentPreserves = open.Count > 0 && open.Peek().Preserve;
            bool preserve = space switch { "preserve" => true, "default" => false, _ => parentPreserves };
            // Content inside an element that preserves space keeps it whatever a child says, which only ever protects more.
            if (!selfClosing) open.Push((tagName, preserve || parentPreserves, preserve && !parentPreserves ? tagEnd : null));
            i = tagEnd;
        }
        return open.Count == 0 ? new ProtectedText(verbatim, []) : null;
    }

    private static bool At(string text, int index, string value) => string.CompareOrdinal(text, index, value, 0, value.Length) == 0;

    // Null when the text at index does not open this construct; false when it does and is not closed.
    private static bool? Enclosed(string text, int index, string opening, string closing, List<TextSpan> spans, ref int next)
    {
        if (!At(text, index, opening)) return null;
        var end = text.IndexOf(closing, index + opening.Length, StringComparison.Ordinal);
        if (end < 0) return false;
        spans.Add(new(index, end + closing.Length));
        next = end + closing.Length;
        return true;
    }

    // Reads "<name attr='value' ...>" or "/>", adding each quoted value to the spans; tagEnd is just after the '>'.
    private static bool StartTag(string text, int index, List<TextSpan> spans, out string name, out string? space, out bool selfClosing, out int tagEnd)
    {
        name = "";
        space = null;
        selfClosing = false;
        tagEnd = index;
        var i = index + 1;
        var nameStart = i;
        while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not ('/' or '>' or '<' or '=' or '"' or '\'')) i++;
        if (i == nameStart) return false;
        name = text[nameStart..i];
        while (true)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (i >= text.Length) return false;
            if (text[i] == '>')
            {
                tagEnd = i + 1;
                return true;
            }
            if (text[i] == '/')
            {
                if (i + 1 >= text.Length || text[i + 1] != '>') return false;
                selfClosing = true;
                tagEnd = i + 2;
                return true;
            }
            var attributeStart = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not ('=' or '>' or '/' or '<' or '"' or '\'')) i++;
            if (i == attributeStart) return false;
            var attribute = text[attributeStart..i];
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (i >= text.Length || text[i] != '=') return false;
            i++;
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (i >= text.Length || text[i] is not ('"' or '\'')) return false;
            var quote = text[i];
            var close = text.IndexOf(quote, i + 1);
            if (close < 0) return false;
            spans.Add(new(i, close + 1));
            if (attribute == "xml:space") space = text[(i + 1)..close];
            i = close + 1;
        }
    }
}
