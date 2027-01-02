namespace WpfStudio.Extensions.Grammars.Rules;

/// <summary>
/// What the groups of a pattern are.
/// </summary>
/// <param name="rules">The rule for each group that has one. Number 0 is the whole match.</param>
internal sealed class Captures(IReadOnlyDictionary<int, GroupRule> rules)
{
    /// <summary>
    /// Nothing is known about any group.
    /// </summary>
    public static Captures None { get; } = new(new Dictionary<int, GroupRule>());

    /// <summary>
    /// The groups that have a rule, from the first to the last.
    /// </summary>
    public IReadOnlyList<int> Numbers { get; } = [.. rules.Keys.Order()];

    /// <summary>
    /// Finds the rule of a group.
    /// </summary>
    /// <param name="number">One of <see cref="Numbers"/>.</param>
    public GroupRule RuleOf(int number) => rules[number];
}
