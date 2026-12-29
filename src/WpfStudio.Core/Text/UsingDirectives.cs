using System.Text.RegularExpressions;

namespace WpfStudio.Core.Text;

/// <summary>Puts using directives where a C# file has its others.</summary>
public static partial class UsingDirectives
{
    /// <summary>
    /// Where a using for a namespace goes, and what is written there; null when the text has one. It goes before the first that sorts
    /// after it, with System first, and otherwise after the last. A file without any gets it at the top, below a comment that opens the file.
    /// </summary>
    public static (int Offset, string Text)? Insertion(string text, string space, string newLine)
    {
        int code = FirstDeclaration().Match(text) is { Success: true } declaration ? declaration.Index : text.Length;
        var directives = Directive().Matches(text).Where(match => match.Index < code).ToArray();
        if (directives.Any(match => match.Groups["name"].Value == space)) return null;
        // A global using, a using static and an alias are kept in groups of their own.
        var plain = directives.Where(match => !match.Groups["global"].Success).ToArray();
        string line = "using " + space + ";" + newLine;
        if (plain.Length > 0)
        {
            var next = plain.FirstOrDefault(match => Compare(match.Groups["name"].Value, space) > 0);
            return next is not null ? (next.Index, line) : (LineAfter(text, plain[^1].Index), line);
        }
        if (directives.Length > 0) return (LineAfter(text, directives[^1].Index), line);
        int top = OpeningComment().Match(text).Length;
        return (top, line + newLine);
    }

    private static int Compare(string one, string other)
    {
        int system = IsSystem(other).CompareTo(IsSystem(one));
        return system != 0 ? system : string.Compare(one, other, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSystem(string space) => space == "System" || space.StartsWith("System.", StringComparison.Ordinal);

    private static int LineAfter(string text, int offset)
    {
        int end = text.IndexOf('\n', offset);
        return end < 0 ? text.Length : end + 1;
    }

    [GeneratedRegex(@"^[ \t]*(?<global>global[ \t]+)?using[ \t]+(?<name>[\w.]+)[ \t]*;", RegexOptions.Multiline)]
    private static partial Regex Directive();

    [GeneratedRegex(@"\b(class|struct|record|interface|enum|delegate)\s+[A-Za-z_@]")]
    private static partial Regex FirstDeclaration();

    // Comment lines and the blank ones after them.
    [GeneratedRegex(@"\A(//(?!/)[^\n]*\n)+(\s*\n)*")]
    private static partial Regex OpeningComment();
}
