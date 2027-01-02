using System.Text.RegularExpressions;
using WpfStudio.Extensions.Grammars.Patterns;

namespace WpfStudio.Extensions.Grammars.Coloring;

/// <summary>
/// Finds patterns in one line, and keeps what it has found, because every pattern is looked for again after each word.
/// </summary>
/// <param name="line">The line.</param>
/// <param name="isFirst">Whether it is the file's first line.</param>
internal sealed class LineMatches(string line, bool isFirst)
{
    private readonly Dictionary<Pattern, Found> _found = [];

    /// <summary>
    /// Finds the first place of a pattern.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="from">Where the search begins.</param>
    /// <param name="isAnchored">Whether a block has just begun there.</param>
    /// <returns>Null when the pattern isn't in the rest of the line.</returns>
    public Match? Find(Pattern pattern, int from, bool isAnchored)
    {
        var place = new PatternPlace(isFirst, isAnchored);
        if (!pattern.IsPlaceless)
        {
            return pattern.Find(line, from, place);
        }

        if (_found.TryGetValue(pattern, out var found) && from >= found.From && (found.Match is null || found.Match.Index >= from))
        {
            return found.Match;
        }

        var match = pattern.Find(line, from, place);
        _found[pattern] = new Found(from, match);

        return match;
    }

    private sealed record Found(int From, Match? Match);
}
