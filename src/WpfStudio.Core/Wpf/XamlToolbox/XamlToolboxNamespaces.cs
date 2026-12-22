using System.Text.RegularExpressions;

namespace WpfStudio.Core.Wpf.XamlToolbox;

/// <summary>
/// The prefix a XAML file uses for a CLR namespace, and the declaration to add to its root element when it has none:
/// <paramref name="Offset"/> and <paramref name="Text"/> make the insertion, and <paramref name="Text"/> is empty when the
/// file already maps the namespace.
/// </summary>
public sealed record XamlToolboxNamespaceEdit(string Prefix, int Offset, string Text)
{
    public bool AddsDeclaration => Text.Length > 0;
}

public static partial class XamlToolboxNamespaces
{
    /// <summary>
    /// The prefix for <paramref name="clrNamespace"/> in <paramref name="document"/>: the one the root already declares, or a new
    /// one: <c>local</c> for the namespace of the file's own <c>x:Class</c>, otherwise the namespace's last part in lower case,
    /// numbered when taken. Null when the document has no root start tag to declare it on.
    /// </summary>
    public static XamlToolboxNamespaceEdit? Map(string document, string clrNamespace)
    {
        if (RootStartTag(document) is not { } root) return null;
        var tag = document[root.Start..root.End];
        var declared = Declarations().Matches(tag).Select(match => (Match: match, Prefix: match.Groups["prefix"].Value, Value: match.Groups["value"].Value)).ToArray();
        foreach (var declaration in declared)
            if (declaration.Prefix.Length > 0 && declaration.Value == "clr-namespace:" + clrNamespace || declaration.Value.StartsWith("clr-namespace:" + clrNamespace + ";", StringComparison.Ordinal))
                return new(declaration.Prefix, root.Start, "");
        var classNamespace = ClassAttribute().Match(tag) is { Success: true } @class && @class.Groups["name"].Value.LastIndexOf('.') is var dot and > 0
            ? @class.Groups["name"].Value[..dot] : null;
        var lastPart = clrNamespace[(clrNamespace.LastIndexOf('.') + 1)..];
        var candidate = clrNamespace == classNamespace ? "local" : new string(lastPart.Where(char.IsAsciiLetterOrDigit).ToArray()).ToLowerInvariant();
        if (candidate.Length == 0 || !char.IsAsciiLetter(candidate[0])) candidate = "local";
        var taken = declared.Select(declaration => declaration.Prefix).ToHashSet(StringComparer.Ordinal);
        var prefix = candidate;
        for (var number = 2; taken.Contains(prefix); number++) prefix = candidate + number;
        // The declaration goes after the root's last xmlns, on a line of its own aligned with it when the declarations are one a line.
        var anchor = declared.Length > 0 ? declared[^1].Match : null;
        int offset = anchor is null ? root.NameEnd : root.Start + anchor.Index + anchor.Length;
        var separator = " ";
        if (anchor is not null)
        {
            int attributeStart = root.Start + anchor.Index;
            int lineStart = document.LastIndexOf('\n', Math.Max(0, attributeStart - 1)) + 1;
            var lead = document[lineStart..attributeStart];
            if (lineStart > root.Start && lead.Trim().Length == 0) separator = XamlToolboxInsertion.NewLine(document) + lead;
        }
        return new(prefix, offset, $"{separator}xmlns:{prefix}=\"clr-namespace:{clrNamespace}\"");
    }

    /// <summary>The root element's start tag: where it starts, where its name ends and where it ends (after '>').</summary>
    private static (int Start, int NameEnd, int End)? RootStartTag(string document)
    {
        int i = 0;
        while ((i = document.IndexOf('<', i)) >= 0)
        {
            if (string.CompareOrdinal(document, i, "<!--", 0, 4) == 0)
            {
                var close = document.IndexOf("-->", i, StringComparison.Ordinal);
                if (close < 0) return null;
                i = close + 3;
                continue;
            }
            if (i + 1 < document.Length && document[i + 1] is '?' or '!')
            {
                var close = document.IndexOf('>', i);
                if (close < 0) return null;
                i = close + 1;
                continue;
            }
            int nameEnd = i + 1;
            while (nameEnd < document.Length && !char.IsWhiteSpace(document[nameEnd]) && document[nameEnd] is not ('>' or '/')) nameEnd++;
            char quote = '\0';
            for (int j = nameEnd; j < document.Length; j++)
            {
                char c = document[j];
                if (quote != '\0')
                {
                    if (c == quote) quote = '\0';
                    continue;
                }
                if (c is '"' or '\'') quote = c;
                else if (c == '>') return (i, nameEnd, j + 1);
                else if (c == '<') return null;
            }
            return null;
        }
        return null;
    }

    [GeneratedRegex(@"\bxmlns(?::(?<prefix>[A-Za-z_][\w.-]*))?\s*=\s*(?<q>[""'])(?<value>.*?)\k<q>", RegexOptions.Singleline)]
    private static partial Regex Declarations();

    [GeneratedRegex(@"\bx:Class\s*=\s*(?<q>[""'])(?<name>[^""']*)\k<q>")]
    private static partial Regex ClassAttribute();
}
