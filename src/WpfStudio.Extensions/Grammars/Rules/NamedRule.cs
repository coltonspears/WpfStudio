namespace WpfStudio.Extensions.Grammars.Rules;

/// <summary>
/// A rule that gives text a name, such as "comment.line".
/// </summary>
internal abstract class NamedRule : GrammarRule
{
    /// <summary>
    /// The name. Null when the text gets none.
    /// </summary>
    public string? Name { get; init; }
}
