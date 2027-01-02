using WpfStudio.Extensions.Grammars.Patterns;

namespace WpfStudio.Extensions.Grammars.Rules;

/// <summary>
/// Names everything from one pattern to another, over any number of lines.
/// </summary>
/// <param name="begin">What it begins with.</param>
/// <param name="end">What it ends with, or what every line of it has.</param>
internal sealed class BlockRule(Pattern begin, Pattern end) : NamedRule, IPartRule
{
    /// <summary>
    /// What it begins with.
    /// </summary>
    public Pattern Begin { get; } = begin;

    /// <summary>
    /// What it ends with, or what every line of it has.
    /// </summary>
    public Pattern End { get; } = end;

    /// <summary>
    /// Whether it goes on for as long as every line has <see cref="End"/>.
    /// </summary>
    public bool IsWhile { get; init; }

    /// <summary>
    /// Whether the rules within it come before its end when both fit at the same place.
    /// </summary>
    public bool IsEndLast { get; init; }

    /// <summary>
    /// The name of what is between its begin and its end. Null when that gets none.
    /// </summary>
    public string? ContentName { get; init; }

    /// <summary>
    /// What the groups of its begin are.
    /// </summary>
    public Captures BeginCaptures { get; init; } = Captures.None;

    /// <summary>
    /// What the groups of its end are.
    /// </summary>
    public Captures EndCaptures { get; init; } = Captures.None;

    /// <inheritdoc/>
    public IReadOnlyList<GrammarRule> Parts { get; init; } = [];
}
