using System.Globalization;
using System.Text.RegularExpressions;

namespace WpfStudio.Extensions.Grammars.Coloring;

/// <summary>
/// Puts what a pattern has found into names such as "keyword.$1" and into the ends of blocks such as "\1".
/// </summary>
internal static partial class NameTemplate
{
    /// <summary>
    /// Writes a name.
    /// </summary>
    /// <param name="name">The name, in which "$1" and "${1:/downcase}" stand for what the groups have found.</param>
    /// <param name="match">What was found.</param>
    public static string? Fill(string? name, Match match) =>
        name is null || !name.Contains('$', StringComparison.Ordinal) ? name : Places().Replace(name, place => TextFor(place, match));

    /// <summary>
    /// Writes the end of a block.
    /// </summary>
    /// <param name="pattern">The end, in which "\1" stands for what the first group of the begin has found.</param>
    /// <param name="match">What the begin has found.</param>
    public static string FillEnd(string pattern, Match match) =>
        References().Replace(pattern, place => place.Groups[1].Success ? Escape(match.Groups[Number(place.Groups[1])].Value) : place.Value);

    /// <summary>
    /// Whether the end of a block depends on its begin.
    /// </summary>
    /// <param name="pattern">The end.</param>
    public static bool Refers(string pattern) => References().Matches(pattern).Any(place => place.Groups[1].Success);

    private static string TextFor(Match place, Match match)
    {
        var number = place.Groups[1].Success ? place.Groups[1] : place.Groups[2];
        var text = match.Groups[Number(number)].Value.TrimStart('.');

        return place.Groups[3].Value switch
        {
            "downcase" => text.ToLowerInvariant(),
            "upcase"   => text.ToUpperInvariant(),
            _          => text
        };
    }

    private static int Number(Group digits) => int.Parse(digits.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture);

    private static string Escape(string text) => string.Concat(text.Select(character => char.IsLetterOrDigit(character) || character == '_' ? character.ToString() : $"\\x{{{(int)character:X}}}"));

    [GeneratedRegex(@"\$(\d{1,2})|\$\{(\d{1,2}):/(downcase|upcase)\}")]
    private static partial Regex Places();

    // Any other character after a backslash is read as well, so that "\\1" isn't taken for one.
    [GeneratedRegex(@"\\(?:(\d{1,2})|.)", RegexOptions.Singleline)]
    private static partial Regex References();
}
