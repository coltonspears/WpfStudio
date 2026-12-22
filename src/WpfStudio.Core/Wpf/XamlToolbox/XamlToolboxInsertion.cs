using System.Text;
using System.Text.RegularExpressions;
using WpfStudio.Core.Text;

namespace WpfStudio.Core.Wpf.XamlToolbox;

/// <summary>
/// How an element goes in at a caret. <see cref="SnippetBody"/> is for the editor's snippet session, which indents each line
/// to the caret's line and writes the file's line breaks itself. <see cref="Text"/> is the same XAML as plain text, already
/// indented and with the file's line breaks, for when no editor shows the document; the first field's default value is
/// selected, at <see cref="SelectionStart"/> within it.
/// </summary>
public sealed record XamlToolboxInsertPlan(int Offset, string SnippetBody, string Text, int SelectionStart, int SelectionLength);

public static partial class XamlToolboxInsertion
{
    /// <summary>Plans inserting <paramref name="snippet"/> (four-space levels, '\n' line breaks) at <paramref name="caret"/>.</summary>
    public static XamlToolboxInsertPlan Plan(string document, int caret, string snippet)
    {
        caret = Math.Clamp(caret, 0, document.Length);
        int lineStart = caret == 0 ? 0 : document.LastIndexOf('\n', caret - 1) + 1;
        int lineEnd = document.IndexOf('\n', caret);
        if (lineEnd < 0) lineEnd = document.Length;
        if (lineEnd > caret && document[lineEnd - 1] == '\r') lineEnd--;
        var before = document[lineStart..caret];
        var after = document[caret..lineEnd];
        // Text before the caret on its line: the element starts a line of its own, one level in when the text opens an element.
        if (before.Trim().Length > 0 && OpensElement(before)) snippet = "    " + snippet.Replace("\n", "\n    ", StringComparison.Ordinal);
        var prefix = before.Trim().Length > 0 ? "\n" : "";
        var suffix = after.Trim().Length > 0 ? "\n" : "";
        var body = prefix + snippet + suffix;
        var (text, start, length) = Render(body, LineIndentation(document, lineStart), IndentUnit(document), NewLine(document));
        return new(caret, body, text, start, length);
    }

    /// <summary>The whitespace a line starts with.</summary>
    public static string LineIndentation(string document, int lineStart)
    {
        int end = lineStart;
        while (end < document.Length && document[end] is ' ' or '\t') end++;
        return document[lineStart..end];
    }

    /// <summary>The file's line break: CRLF when it has one, otherwise LF.</summary>
    public static string NewLine(string document) => document.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    /// <summary>
    /// One level of the file's indentation: a tab when more element lines start with tabs than with spaces, otherwise the
    /// smallest indentation of a line that starts an element (attribute lines are often aligned to a column, so they do not count).
    /// </summary>
    public static string IndentUnit(string document)
    {
        int tabs = 0, spaces = 0, smallest = int.MaxValue;
        foreach (Match line in ElementLine().Matches(document))
        {
            var indentation = line.Groups[1].Value;
            if (indentation.Length == 0) continue;
            if (indentation[0] == '\t')
            {
                tabs++;
                continue;
            }
            if (indentation.Contains('\t', StringComparison.Ordinal)) continue;
            spaces++;
            smallest = Math.Min(smallest, indentation.Length);
        }
        if (tabs > spaces) return "\t";
        return spaces == 0 ? "    " : new string(' ', Math.Clamp(smallest, 1, 8));
    }

    /// <summary>The snippet as plain text: fields at their defaults, each line break followed by the caret line's indentation.</summary>
    private static (string Text, int Start, int Length) Render(string body, string indentation, string unit, string newline)
    {
        var builder = new StringBuilder(body.Length + 64);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        int start = -1, length = 0, caret = -1;
        foreach (var part in SnippetCatalog.Parse(body))
        {
            switch (part)
            {
                case SnippetLiteral literal:
                    builder.Append(LineBreak().Replace(literal.Text, match => newline + indentation + string.Concat(Enumerable.Repeat(unit, match.Groups[1].Length / 4))));
                    break;
                case SnippetField field:
                    values[field.Name] = field.Default;
                    if (start < 0)
                    {
                        start = builder.Length;
                        length = field.Default.Length;
                    }
                    builder.Append(field.Default);
                    break;
                case SnippetMirror mirror:
                    builder.Append(values.GetValueOrDefault(mirror.Name, mirror.Name));
                    break;
                case SnippetCaret:
                    caret = builder.Length;
                    break;
            }
        }
        if (start < 0) start = caret >= 0 ? caret : builder.Length;
        return (builder.ToString(), start, length);
    }

    /// <summary>Whether text ends with a start tag that is still open, such as <c>&lt;Grid&gt;</c> but not <c>&lt;Grid /&gt;</c> or <c>&lt;/Grid&gt;</c>.</summary>
    private static bool OpensElement(string text)
    {
        var trimmed = text.TrimEnd();
        if (!trimmed.EndsWith('>') || trimmed.EndsWith("/>", StringComparison.Ordinal) || trimmed.EndsWith("-->", StringComparison.Ordinal)) return false;
        var open = trimmed.LastIndexOf('<');
        return open >= 0 && open + 1 < trimmed.Length && trimmed[open + 1] is not ('/' or '!' or '?');
    }

    [GeneratedRegex(@"\n((?:    )*)")]
    private static partial Regex LineBreak();

    [GeneratedRegex(@"(?m)^([ \t]*)</?[A-Za-z]")]
    private static partial Regex ElementLine();
}
