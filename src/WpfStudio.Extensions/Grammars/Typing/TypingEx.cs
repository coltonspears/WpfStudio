using System.Text.RegularExpressions;

namespace WpfStudio.Extensions.Grammars.Typing;

/// <summary>
/// Small helpers for typing.
/// </summary>
internal static class TypingEx
{
    /// <summary>
    /// Whether a pattern is in a text. One that takes too long isn't.
    /// </summary>
    /// <param name="pattern">The pattern. Null is in no text.</param>
    /// <param name="text">The text.</param>
    public static bool Fits(this Regex? pattern, string text)
    {
        try
        {
            return pattern is not null && pattern.IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    /// <summary>
    /// Takes one step from the start of a line.
    /// </summary>
    /// <param name="margin">The spaces and tabs that the line begins with.</param>
    /// <param name="step">One step.</param>
    public static string Shorten(this string margin, string step)
    {
        if (margin.EndsWith('\t'))
        {
            return margin[..^1];
        }

        var spaces = margin.Length - margin.TrimEnd(' ').Length;

        return margin[..^Math.Min(spaces, Math.Max(1, step.Length))];
    }
}
