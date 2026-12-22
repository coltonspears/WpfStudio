namespace WpfStudio.Core.Wpf.SvgImport;

/// <summary>
/// The simple CSS that SVG editors write in a <c>&lt;style&gt;</c> element (Illustrator's <c>.cls-1{fill:#123}</c>,
/// Inkscape's id rules): element, class and id selectors, compounds of them (<c>path.a.b</c>) and comma lists. A rule with
/// any other selector (descendants, pseudo-classes, attributes) and at-rules are left out.
/// </summary>
public sealed class SvgImportStyleSheet
{
    private readonly List<Rule> _rules = [];

    private sealed record Rule(string? Element, string? Id, string[] Classes, int Specificity, int Order, IReadOnlyList<KeyValuePair<string, string>> Declarations);

    public int RuleCount => _rules.Count;

    public void Add(string css)
    {
        css = RemoveComments(css);
        int position = 0;
        while (position < css.Length)
        {
            int open = css.IndexOf('{', position);
            if (open < 0) return;
            var selectorText = css[position..open].Trim();
            int close = FindClose(css, open);
            var body = css[(open + 1)..Math.Max(open + 1, close)];
            position = close < 0 ? css.Length : close + 1;
            // An at-rule (@media, @font-face) is skipped with its block.
            if (selectorText.StartsWith('@')) continue;
            var declarations = ParseDeclarations(body);
            if (declarations.Count == 0) continue;
            foreach (var selector in selectorText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (ParseSelector(selector) is { } parsed)
                    _rules.Add(parsed with { Order = _rules.Count, Declarations = declarations });
        }
    }

    /// <summary>The declarations of every rule that matches, weakest first, so a later one in the list wins.</summary>
    public IEnumerable<KeyValuePair<string, string>> Matching(string element, string? id, string? classAttribute)
    {
        if (_rules.Count == 0) yield break;
        var classes = (classAttribute ?? "").Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var rule in _rules.Where(rule => Matches(rule, element, id, classes)).OrderBy(rule => rule.Specificity).ThenBy(rule => rule.Order))
            foreach (var declaration in rule.Declarations) yield return declaration;
    }

    private static bool Matches(Rule rule, string element, string? id, string[] classes) =>
        (rule.Element is null || rule.Element == element) && (rule.Id is null || rule.Id == id) && rule.Classes.All(classes.Contains);

    private static Rule? ParseSelector(string selector)
    {
        if (selector == "*") return new(null, null, [], 0, 0, []);
        string? element = null, id = null;
        var classes = new List<string>();
        int position = 0;
        while (position < selector.Length)
        {
            char marker = selector[position];
            int start = marker is '.' or '#' ? position + 1 : position;
            int end = start;
            while (end < selector.Length && (char.IsLetterOrDigit(selector[end]) || selector[end] is '-' or '_')) end++;
            if (end == start) return null; // a combinator, pseudo-class or attribute selector
            var name = selector[start..end];
            if (marker == '.') classes.Add(name);
            else if (marker == '#')
            {
                if (id is not null) return null;
                id = name;
            }
            else
            {
                if (position != 0) return null;
                element = name;
            }
            position = end;
        }
        return new(element, id, [.. classes], (id is null ? 0 : 100) + classes.Count * 10 + (element is null ? 0 : 1), 0, []);
    }

    /// <summary><c>fill:#123; stroke : red !important</c> as name and value pairs, names lower-cased, <c>!important</c> dropped.</summary>
    public static List<KeyValuePair<string, string>> ParseDeclarations(string? text)
    {
        var result = new List<KeyValuePair<string, string>>();
        if (string.IsNullOrWhiteSpace(text)) return result;
        foreach (var part in RemoveComments(text).Split(';'))
        {
            int colon = part.IndexOf(':');
            if (colon <= 0) continue;
            var name = part[..colon].Trim().ToLowerInvariant();
            var value = part[(colon + 1)..].Trim();
            if (value.EndsWith("!important", StringComparison.OrdinalIgnoreCase)) value = value[..^"!important".Length].Trim();
            if (name.Length > 0 && value.Length > 0) result.Add(new(name, value));
        }
        return result;
    }

    private static int FindClose(string css, int open)
    {
        int depth = 0;
        for (int i = open; i < css.Length; i++)
        {
            if (css[i] == '{') depth++;
            else if (css[i] == '}' && --depth == 0) return i;
        }
        return -1;
    }

    private static string RemoveComments(string text)
    {
        int start = text.IndexOf("/*", StringComparison.Ordinal);
        if (start < 0) return text;
        var builder = new System.Text.StringBuilder(text.Length);
        int position = 0;
        while (start >= 0)
        {
            builder.Append(text, position, start - position);
            int end = text.IndexOf("*/", start + 2, StringComparison.Ordinal);
            position = end < 0 ? text.Length : end + 2;
            start = position < text.Length ? text.IndexOf("/*", position, StringComparison.Ordinal) : -1;
        }
        if (position < text.Length) builder.Append(text, position, text.Length - position);
        return builder.ToString();
    }
}
