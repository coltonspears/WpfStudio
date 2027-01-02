using System.Text.RegularExpressions;

namespace WpfStudio.Extensions.Host.Automation.Texts;

/// <summary>
/// Searches a text with the options of the automation model.
/// </summary>
internal static class TextSearch
{
    private const int MatchWholeWord = 2;
    private const int MatchCase = 4;
    private const int RegularExpression = 8;

    /// <summary>
    /// Finds the next place of a pattern.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="pattern">What to look for.</param>
    /// <param name="from">Where to begin.</param>
    /// <param name="options">The options, as the model counts them.</param>
    /// <returns>The place, or null.</returns>
    public static FoundText? Find(string text, string pattern, int from, int options)
    {
        var expression = (options & RegularExpression) != 0 ? pattern : Regex.Escape(pattern);
        expression = (options & MatchWholeWord) != 0 ? $@"\b(?:{expression})\b" : expression;
        var found = new Regex(expression, ((options & MatchCase) != 0 ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.Multiline, TimeSpan.FromSeconds(5)).Match(text, from);

        return found.Success ? new FoundText(found.Index, found.Length) : null;
    }
}
