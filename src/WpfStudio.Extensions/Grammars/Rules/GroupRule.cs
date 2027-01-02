namespace WpfStudio.Extensions.Grammars.Rules;

/// <summary>
/// Several rules together: a whole grammar, an entry of a repository, or what a group of a pattern is made of.
/// </summary>
internal sealed class GroupRule : NamedRule, IPartRule
{
    /// <inheritdoc/>
    public IReadOnlyList<GrammarRule> Parts { get; init; } = [];
}
