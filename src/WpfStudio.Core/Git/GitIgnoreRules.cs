using System.Text;

namespace WpfStudio.Core.Git;

/// <summary>What a rule added to <c>.gitignore</c> covers.</summary>
public enum GitIgnoreScope { File, Folder, Extension }

/// <summary>Writes rules for a repository's own <c>.gitignore</c> file.</summary>
public static class GitIgnoreRules
{
    /// <summary>The rule for a path in the repository; null when there is none, such as the folder of a file at the root.</summary>
    public static string? RuleFor(string relativePath, GitIgnoreScope scope)
    {
        var path = relativePath.Replace('\\', '/');
        var name = path.TrimEnd('/');
        name = name[(name.LastIndexOf('/') + 1)..];
        switch (scope)
        {
            case GitIgnoreScope.File:
                // Without the slash in front it would match a file of that name in every folder.
                return "/" + Escape(path);
            case GitIgnoreScope.Folder:
                int folder = path.TrimEnd('/').LastIndexOf('/');
                return folder <= 0 ? null : $"/{Escape(path[..folder])}/";
            default:
                int dot = name.LastIndexOf('.');
                return dot < 0 || dot == name.Length - 1 || path.EndsWith('/') ? null : "*" + Escape(name[dot..]);
        }
    }

    /// <summary>The text of a <c>.gitignore</c> with a rule on a line of its own at the end; the same text when it has that rule.</summary>
    public static string Add(string text, string rule)
    {
        if (text.Split('\n').Any(line => line.TrimEnd('\r') == rule)) return text;
        var newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        return text.Length == 0 || text.EndsWith('\n') ? text + rule + newLine : text + newLine + rule + newLine;
    }

    /// <summary>The characters of a pattern that stand for others, taken as they are.</summary>
    private static string Escape(string path)
    {
        var escaped = new StringBuilder(path.Length);
        foreach (var letter in path)
        {
            if (letter is '*' or '?' or '[' or ']') escaped.Append('\\');
            escaped.Append(letter);
        }
        // A space at the end would be dropped.
        if (path.EndsWith(' ')) escaped.Insert(escaped.Length - 1, '\\');
        return escaped.ToString();
    }
}
