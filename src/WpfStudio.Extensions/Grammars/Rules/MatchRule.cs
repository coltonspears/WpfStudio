using WpfStudio.Extensions.Grammars.Patterns;

namespace WpfStudio.Extensions.Grammars.Rules;

/// <summary>
/// Names what one pattern finds within a line.
/// </summary>
/// <param name="pattern">The pattern.</param>
internal sealed class MatchRule(Pattern pattern) : NamedRule
{
    /// <summary>
    /// The pattern.
    /// </summary>
    public Pattern Pattern { get; } = pattern;

    /// <summary>
    /// What the pattern's groups are.
    /// </summary>
    public Captures Captures { get; init; } = Captures.None;
}
