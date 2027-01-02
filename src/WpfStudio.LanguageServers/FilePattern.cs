using System.Text;
using System.Text.RegularExpressions;

namespace WpfStudio.LanguageServers;

/// <summary>
/// A pattern for paths, such as "**/*.py" or "*.{js,ts}".
/// </summary>
public sealed class FilePattern
{
    private static readonly TimeSpan s_patience = TimeSpan.FromMilliseconds(100);

    private readonly Regex _regex;

    /// <summary>
    /// Reads a pattern.
    /// </summary>
    /// <param name="pattern">The pattern. One without a slash is for the name alone, in any folder.</param>
    public FilePattern(string pattern) =>
        _regex = new Regex($"^{(pattern.Contains('/') ? "" : "(?:.*/)?")}{Translate(pattern.TrimStart('/'))}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, s_patience);

    /// <summary>
    /// Whether a file fits.
    /// </summary>
    /// <param name="path">The path below the folder of the solution.</param>
    public bool Fits(string path) => _regex.IsMatch(path.Replace('\\', '/'));

    private static string Translate(string pattern)
    {
        var regex = new StringBuilder();
        for (var at = 0; at < pattern.Length; at++)
        {
            var rest = pattern.AsSpan(at);
            if (rest.StartsWith("**/"))
            {
                regex.Append("(?:.*/)?");
                at += 2;
            }
            else if (rest.StartsWith("**"))
            {
                regex.Append(".*");
                at++;
            }
            else
            {
                regex.Append(pattern[at] switch
                {
                    '*'           => "[^/]*",
                    '?'           => "[^/]",
                    '{'           => "(?:",
                    '}'           => ")",
                    ','           => "|",
                    var character => Regex.Escape(character.ToString())
                });
            }
        }

        return regex.ToString();
    }
}
