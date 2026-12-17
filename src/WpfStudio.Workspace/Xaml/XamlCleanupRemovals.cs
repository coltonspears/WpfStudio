using static WpfStudio.Workspace.Xaml.XamlSyntax;

namespace WpfStudio.Workspace.Xaml;

/// <summary>
/// The text a cleanup removal takes out, chosen so the file reads as if the markup had never been there: an element on lines of
/// its own takes those lines, the comment directly above it when that comment is plainly its own, and one of the blank lines
/// that would otherwise meet; an attribute takes the whitespace before it.
/// </summary>
internal static class XamlCleanupRemovals
{
    public static (int Start, int End) Element(string text, Element element)
    {
        var edit = XamlInspections.Removal(text, element.Start, element.End);
        int start = edit.Start, end = edit.Start + edit.Length;
        if (start > 0 && text[start - 1] is not ('\n' or '\r')) return (start, end);
        if (OwnComment(text, start, end) is { } comment) start = comment;
        // Removing a block between two blank lines would leave them together; before a closing tag, a blank line would be left dangling.
        if (PreviousLineBlank(text, start) is { } previous)
        {
            if (BlankLineEnd(text, end) is { } next) end = next;
            else if (StartsClosingTag(text, end)) start = previous;
        }
        return (start, end);
    }

    public static (int Start, int End) Attribute(string text, XamlSyntax.Attribute attribute)
    {
        var edit = XamlInspections.Removal(text, attribute);
        return (edit.Start, edit.Start + edit.Length);
    }

    /// <summary>
    /// Where a comment that belongs to the element starts. A comment is the element's own when it sits on the line right above it
    /// with nothing else on its lines, and the element is not followed by more of the same block; a heading over several elements
    /// stays when one of them goes.
    /// </summary>
    private static int? OwnComment(string text, int lineStart, int end)
    {
        int previousEnd = lineStart;
        if (previousEnd > 0 && text[previousEnd - 1] == '\n') previousEnd--;
        if (previousEnd > 0 && text[previousEnd - 1] == '\r') previousEnd--;
        if (previousEnd == lineStart) return null;
        while (previousEnd > 0 && text[previousEnd - 1] is ' ' or '\t') previousEnd--;
        if (previousEnd < 7 || !text.AsSpan(0, previousEnd).EndsWith("-->", StringComparison.Ordinal)) return null;
        int open = text.LastIndexOf("<!--", previousEnd - 3, StringComparison.Ordinal);
        if (open < 0 || text.IndexOf("-->", open + 4, StringComparison.Ordinal) != previousEnd - 3) return null;
        if (XamlInspections.IndentBefore(text, open) is not { } indent) return null;
        if (!(BlankLineEnd(text, end) is not null || StartsClosingTag(text, end) || OnlyWhitespace(text, end))) return null;
        return open - indent.Length;
    }

    /// <summary>The start of the line before <paramref name="lineStart"/> when that line is blank.</summary>
    private static int? PreviousLineBlank(string text, int lineStart)
    {
        int at = lineStart;
        if (at > 0 && text[at - 1] == '\n') at--;
        if (at > 0 && text[at - 1] == '\r') at--;
        if (at == lineStart) return null;
        int content = at;
        while (content > 0 && text[content - 1] is ' ' or '\t') content--;
        return content == 0 || text[content - 1] is '\n' or '\r' ? content : null;
    }

    /// <summary>The end of the line starting at <paramref name="lineStart"/>, newline included, when it is blank.</summary>
    private static int? BlankLineEnd(string text, int lineStart)
    {
        int at = lineStart;
        while (at < text.Length && text[at] is ' ' or '\t') at++;
        if (at >= text.Length || text[at] is not ('\r' or '\n')) return null;
        return at + (text[at] == '\r' && at + 1 < text.Length && text[at + 1] == '\n' ? 2 : 1);
    }

    private static bool StartsClosingTag(string text, int at)
    {
        while (at < text.Length && text[at] is ' ' or '\t') at++;
        return at + 1 < text.Length && text[at] == '<' && text[at + 1] == '/';
    }

    private static bool OnlyWhitespace(string text, int at) => text.AsSpan(at).IsWhiteSpace();
}

/// <summary>Applies several cleanup removals to one file in a single edit.</summary>
public static class XamlCleanupEdits
{
    /// <summary>
    /// Takes each span out of <paramref name="text"/>. Spans inside another (an x:Name inside a resource that also goes) are
    /// covered by it; overlapping spans are joined. Spans outside the text are an error, since they were computed for other text.
    /// </summary>
    public static string Apply(string text, IEnumerable<(int Start, int Length)> removals)
    {
        var spans = removals.Where(span => span.Length > 0).OrderBy(span => span.Start).ThenByDescending(span => span.Length).ToList();
        if (spans.Any(span => span.Start < 0 || span.Start + span.Length > text.Length))
            throw new ArgumentOutOfRangeException(nameof(removals), "A removal lies outside the text it was computed for.");
        var result = new System.Text.StringBuilder(text.Length);
        int copied = 0;
        foreach (var (start, length) in spans)
        {
            int end = start + length;
            if (end <= copied) continue;
            if (start > copied) result.Append(text, copied, start - copied);
            copied = Math.Max(copied, end);
        }
        result.Append(text, copied, text.Length - copied);
        return result.ToString();
    }
}
