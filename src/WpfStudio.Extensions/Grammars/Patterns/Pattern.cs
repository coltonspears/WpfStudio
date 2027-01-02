using System.Text.RegularExpressions;

namespace WpfStudio.Extensions.Grammars.Patterns;

/// <summary>
/// A pattern of a grammar.
/// </summary>
internal sealed class Pattern
{
    private static readonly TimeSpan s_longest = TimeSpan.FromMilliseconds(200);

    private readonly Regex?[] _expressions = new Regex?[4];

    /// <summary>
    /// Creates a pattern.
    /// </summary>
    /// <param name="text">Its text, as the grammar has it.</param>
    public Pattern(string text)
    {
        Text = text;
        IsPlaceless = !text.Contains("\\G", StringComparison.Ordinal);
    }

    /// <summary>
    /// Its text, as the grammar has it.
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// Whether what it finds doesn't depend on where the search begins.
    /// </summary>
    public bool IsPlaceless { get; }

    /// <summary>
    /// Why it can't be used. Null while it can.
    /// </summary>
    public string? Fault { get; private set; }

    /// <summary>
    /// Finds it in a line.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="from">Where the search begins.</param>
    /// <param name="place">What is known about that place.</param>
    /// <returns>Null when it isn't there.</returns>
    public Match? Find(string line, int from, PatternPlace place)
    {
        try
        {
            return ExpressionFor(place)?.Match(line, from) is { Success: true } match ? match : null;
        }
        catch (RegexMatchTimeoutException)
        {
            // Some patterns take nearly forever for some lines. They would for every keystroke.
            Fault = $"It takes too long: {Text}";

            return null;
        }
    }

    private Regex? ExpressionFor(PatternPlace place)
    {
        if (Fault is not null)
        {
            return null;
        }

        var index = (place.IsFirstLine ? 1 : 0) + (place.IsAnchored ? 2 : 0);

        return _expressions[index] ??= Compile(place);
    }

    private Regex? Compile(PatternPlace place)
    {
        try
        {
            return new Regex(PatternConverter.Convert(Text, place), RegexOptions.CultureInvariant, s_longest);
        }
        catch (Exception error) when (error is ArgumentException or FormatException or NotSupportedException or OverflowException)
        {
            Fault = error.Message;

            return null;
        }
    }
}
