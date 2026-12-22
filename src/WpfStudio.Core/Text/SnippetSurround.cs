using System.Text;

namespace WpfStudio.Core.Text;

/// <summary>
/// Replace <see cref="Length"/> characters at <see cref="Start"/> with <see cref="Body"/>, a snippet body whose text is final: line
/// breaks and indentation are the document's own and are inserted as they are.
/// </summary>
public sealed record SurroundEdit(int Start, int Length, string Body);

/// <summary>Surround with: the built-in C# wrappers, and the edit that puts the selected lines inside one.</summary>
public static class SnippetSurround
{
    /// <summary>Statement wrappers for C#. Fields come first so the caret lands on the first one; Enter finishes at <c>$end$</c>.</summary>
    public static IReadOnlyList<CodeSnippet> CSharp { get; } =
    [
        Wrapper("if", "if", "if ($condition=true$)\n{\n    $selected$$end$\n}"),
        Wrapper("ifelse", "if … else", "if ($condition=true$)\n{\n    $selected$\n}\nelse\n{\n    $end$\n}"),
        Wrapper("try", "try … catch", "try\n{\n    $selected$\n}\ncatch ($exception=Exception$ ex)\n{\n    $end$throw;\n}"),
        Wrapper("tryf", "try … finally", "try\n{\n    $selected$\n}\nfinally\n{\n    $end$\n}"),
        Wrapper("using", "using", "using ($resource=resource$)\n{\n    $selected$$end$\n}"),
        Wrapper("lock", "lock", "lock ($gate=_gate$)\n{\n    $selected$$end$\n}"),
        Wrapper("for", "for", "for (var $i=i$ = 0; $i$ < $length=length$; $i$++)\n{\n    $selected$$end$\n}"),
        Wrapper("foreach", "foreach", "foreach (var $item=item$ in $collection=items$)\n{\n    $selected$$end$\n}"),
        Wrapper("while", "while", "while ($condition=true$)\n{\n    $selected$$end$\n}"),
        Wrapper("#region", "#region", "#region $name=Region$\n$selected$$end$\n#endregion"),
        Wrapper("#if", "#if", "#if $symbol=DEBUG$\n$selected$$end$\n#endif"),
    ];

    /// <summary>The containers offered for selected XAML elements, through the XAML Wrap refactoring.</summary>
    public static IReadOnlyList<string> XamlContainers { get; } = ["Border", "Grid", "StackPanel", "ScrollViewer", "Viewbox"];

    private static CodeSnippet Wrapper(string shortcut, string title, string body) => new(shortcut, title, ".cs", body) { IsExpansion = false, IsSurround = true };

    /// <summary>
    /// Puts the lines the selection touches where <paramref name="body"/> has <c>$selected$</c>. The wrapper takes the indentation of
    /// the least indented selected line; each level of the body (a tab or four spaces) becomes <paramref name="indentUnit"/>, and the
    /// selected lines keep their indentation relative to one another. Line breaks follow the document. Dollar signs in the selection
    /// are escaped, so its text is never read as a field. Null when the body has no <c>$selected$</c> or the lines are all blank.
    /// </summary>
    public static SurroundEdit? Wrap(string text, int selectionStart, int selectionLength, string body, string indentUnit, int tabSize = 4)
    {
        var marker = body.IndexOf("$selected$", StringComparison.Ordinal);
        if (marker < 0) return null;
        tabSize = Math.Max(1, tabSize);
        int start = Math.Clamp(selectionStart, 0, text.Length), end = Math.Clamp(selectionStart + Math.Max(0, selectionLength), start, text.Length);
        // A selection that ends at the start of a line leaves that line out.
        if (end > start && text[end - 1] == '\n') end--;
        var first = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        var lineEnd = text.IndexOf('\n', end);
        var last = lineEnd < 0 ? text.Length : lineEnd;
        if (last > first && text[last - 1] == '\r') last--;
        var newLine = NewLineOf(text, first);
        var lines = text[first..last].Split('\n').Select(line => line.TrimEnd('\r')).ToArray();
        var filled = lines.Where(line => line.Trim().Length > 0).ToArray();
        if (filled.Length == 0) return null;
        var common = filled.Min(line => Columns(Leading(line), tabSize));
        var baseIndent = Leading(filled.First(line => Columns(Leading(line), tabSize) == common));

        var output = new StringBuilder();
        var templateLines = body.Split('\n');
        var placed = false;
        for (var index = 0; index < templateLines.Length; index++)
        {
            if (index > 0) output.Append(newLine);
            var template = templateLines[index].TrimEnd('\r');
            var content = template.TrimStart(' ', '\t');
            var indent = baseIndent + Levels(template[..^content.Length], indentUnit);
            var at = placed ? -1 : content.IndexOf("$selected$", StringComparison.Ordinal);
            if (at < 0)
            {
                // A second $selected$ has nothing left to hold.
                if (content.Trim().Length > 0) output.Append(indent).Append(content.Replace("$selected$", "", StringComparison.Ordinal));
                continue;
            }
            placed = true;
            string prefix = content[..at], suffix = content[(at + "$selected$".Length)..].Replace("$selected$", "", StringComparison.Ordinal);
            for (var line = 0; line < lines.Length; line++)
            {
                if (line > 0) output.Append(newLine);
                var source = lines[line];
                var code = source.TrimStart(' ', '\t');
                var head = line == 0 ? prefix : "";
                var tail = line == lines.Length - 1 ? suffix : "";
                if (code.Length == 0 && head.Length == 0 && tail.Length == 0) continue;
                var relative = code.Length == 0 ? "" : Beyond(Leading(source), common, tabSize);
                output.Append(indent).Append(head).Append(relative).Append(code.Replace("$", "$$", StringComparison.Ordinal)).Append(tail);
            }
        }
        return new SurroundEdit(first, last - first, output.ToString());
    }

    /// <summary>The line break the document uses: the one ending the first selected line, else the first anywhere, else CRLF.</summary>
    private static string NewLineOf(string text, int from)
    {
        var at = text.IndexOf('\n', from);
        if (at < 0) at = text.IndexOf('\n');
        return at < 0 ? "\r\n" : at > 0 && text[at - 1] == '\r' ? "\r\n" : "\n";
    }

    private static string Leading(string line) => line[..(line.Length - line.TrimStart(' ', '\t').Length)];

    private static int Columns(string whitespace, int tabSize)
    {
        var column = 0;
        foreach (var c in whitespace) column = c == '\t' ? (column / tabSize + 1) * tabSize : column + 1;
        return column;
    }

    /// <summary>The part of a line's indentation past <paramref name="columns"/>; a tab that straddles the mark leaves spaces.</summary>
    private static string Beyond(string whitespace, int columns, int tabSize)
    {
        var column = 0;
        for (var i = 0; i < whitespace.Length; i++)
        {
            if (column >= columns) return whitespace[i..];
            var next = whitespace[i] == '\t' ? (column / tabSize + 1) * tabSize : column + 1;
            if (next > columns) return new string(' ', next - columns) + whitespace[(i + 1)..];
            column = next;
        }
        return "";
    }

    /// <summary>A template's indentation in the editor's unit: each tab or four spaces is a level; spaces left over stay.</summary>
    private static string Levels(string whitespace, string indentUnit)
    {
        var result = new StringBuilder();
        var spaces = 0;
        foreach (var c in whitespace)
        {
            if (c == '\t')
            {
                result.Append(indentUnit);
                spaces = 0;
                continue;
            }
            if (++spaces == 4)
            {
                result.Append(indentUnit);
                spaces = 0;
            }
        }
        return result.Append(' ', spaces).ToString();
    }
}
