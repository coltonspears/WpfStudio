using System.Text;
using System.Text.RegularExpressions;

namespace WpfStudio.Core.Search;

/// <summary>
/// The "files to include" and "files to exclude" boxes of Find in workspace: comma or semicolon separated globs such as
/// <c>*.xaml, ViewModels/**</c>. A glob without a slash is about the file's name wherever it is (<c>*.cs</c>); one with a
/// slash is about the folders on its path (<c>ViewModels/**</c>, <c>**/Generated/**</c>), at any depth unless it starts with a
/// slash, which ties it to the workspace folder (<c>/src/**</c>). <c>*</c> stands for any
/// part of a name, <c>**</c> for any number of folders, <c>?</c> for one character. Case is ignored, and both slashes work.
/// </summary>
public sealed class GlobFilter
{
    private readonly Regex[] _include, _exclude;

    private GlobFilter(Regex[] include, Regex[] exclude) => (_include, _exclude) = (include, exclude);

    /// <summary>Every file passes an empty filter.</summary>
    public static GlobFilter All { get; } = new([], []);

    public bool IsEmpty => _include.Length == 0 && _exclude.Length == 0;

    /// <summary>A filter from the two boxes as typed; blank boxes leave every file in.</summary>
    public static GlobFilter Parse(string? include, string? exclude)
    {
        var (included, excluded) = (Patterns(include), Patterns(exclude));
        return included.Length == 0 && excluded.Length == 0 ? All : new(included, excluded);
    }

    /// <summary>The globs of one box: split at commas and semicolons, trimmed, blanks dropped.</summary>
    public static IReadOnlyList<string> Split(string? text) =>
        (text ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static Regex[] Patterns(string? text) => Split(text).Select(ToRegex).ToArray();

    /// <summary>
    /// Whether a file is searched: it matches an include glob (or there are none) and no exclude glob.
    /// <paramref name="relativePath"/> is its path from the workspace folder; either slash may separate its parts.
    /// </summary>
    public bool Matches(string relativePath)
    {
        if (IsEmpty) return true;
        var path = relativePath.Replace('\\', '/').TrimStart('/');
        return (_include.Length == 0 || _include.Any(glob => glob.IsMatch(path))) && !_exclude.Any(glob => glob.IsMatch(path));
    }

    /// <summary>
    /// A glob as an expression over the whole relative path. Unless it starts with a slash it may be preceded by any
    /// folders, so <c>*.cs</c> is any C# file and <c>ViewModels/**</c> any file in a ViewModels folder; a trailing slash
    /// or a plain name without wildcards also takes in what is under it.
    /// </summary>
    internal static Regex ToRegex(string glob)
    {
        var text = glob.Replace('\\', '/').Trim();
        if (text.StartsWith("./", StringComparison.Ordinal)) text = text[1..];
        bool anywhere = !text.StartsWith('/');
        if (text.EndsWith('/')) text += "**";
        text = text.TrimStart('/');
        var expression = new StringBuilder(anywhere ? "^(?:.*/)?" : "^");
        for (int index = 0; index < text.Length; index++)
        {
            char character = text[index];
            if (character == '*' && index + 1 < text.Length && text[index + 1] == '*')
            {
                index++;
                // "**/" is any number of folders, none included; a final "**" is anything below.
                if (index + 1 < text.Length && text[index + 1] == '/')
                {
                    index++;
                    expression.Append("(?:.*/)?");
                }
                else expression.Append(".*");
            }
            else if (character == '*') expression.Append("[^/]*");
            else if (character == '?') expression.Append("[^/]");
            else expression.Append(Regex.Escape(character.ToString()));
        }
        // "ViewModels" or "src/ViewModels" also means the files in that folder.
        expression.Append(text.Contains('*') || text.Contains('?') ? "$" : "(?:/.*)?$");
        return new Regex(expression.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
