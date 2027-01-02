namespace WpfStudio.Extensions.Grammars.Rules;

/// <summary>
/// A rule with other rules for the text within it.
/// </summary>
internal interface IPartRule
{
    /// <summary>
    /// The rules for the text within it.
    /// </summary>
    IReadOnlyList<GrammarRule> Parts { get; }
}
