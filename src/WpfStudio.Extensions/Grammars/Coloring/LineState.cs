using WpfStudio.Extensions.Grammars.Patterns;
using WpfStudio.Extensions.Grammars.Rules;

namespace WpfStudio.Extensions.Grammars.Coloring;

/// <summary>
/// The blocks that are open at the end of a line.
/// </summary>
public sealed class LineState : IEquatable<LineState>
{
    private readonly int _hash;

    /// <summary>
    /// Opens a block.
    /// </summary>
    /// <param name="outer">The blocks around it.</param>
    /// <param name="rule">What is in it.</param>
    /// <param name="end">What it ends with. Null when it doesn't end.</param>
    /// <param name="names">The names of its begin and end.</param>
    /// <param name="inner">The names of what is in it.</param>
    internal LineState(LineState? outer, IPartRule rule, Pattern? end, ScopePath? names, ScopePath? inner)
    {
        Outer = outer;
        Rule = rule;
        End = end;
        Names = names;
        Inner = inner;
        _hash = HashCode.Combine(outer?._hash ?? 0, rule, end?.Text, inner);
    }

    /// <summary>
    /// The blocks around it.
    /// </summary>
    internal LineState? Outer { get; }

    /// <summary>
    /// What is in it.
    /// </summary>
    internal IPartRule Rule { get; }

    /// <summary>
    /// What it ends with. Null when it doesn't end.
    /// </summary>
    internal Pattern? End { get; }

    /// <summary>
    /// The names of its begin and end.
    /// </summary>
    internal ScopePath? Names { get; }

    /// <summary>
    /// The names of what is in it.
    /// </summary>
    internal ScopePath? Inner { get; }

    /// <summary>
    /// Whether what it begins with took the end of the line as well.
    /// </summary>
    internal bool HasTakenLineEnd { get; init; }

    /// <inheritdoc/>
    public bool Equals(LineState? other)
    {
        var (one, two) = (this, other);
        while (!ReferenceEquals(one, two))
        {
            if (one is null || two is null || one._hash != two._hash || !one.IsLike(two))
            {
                return false;
            }

            (one, two) = (one.Outer, two.Outer);
        }

        return true;
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as LineState);

    /// <inheritdoc/>
    public override int GetHashCode() => _hash;

    private bool IsLike(LineState other) =>
        ReferenceEquals(Rule, other.Rule) && End?.Text == other.End?.Text && HasTakenLineEnd == other.HasTakenLineEnd && Equals(Names, other.Names) && Equals(Inner, other.Inner);
}
