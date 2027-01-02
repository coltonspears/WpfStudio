namespace WpfStudio.Extensions.Grammars.Rules;

/// <summary>
/// The named rules of a grammar or of one of its rules.
/// </summary>
/// <param name="grammar">The grammar's name.</param>
/// <param name="parent">The repository around it. Null for the grammar's own.</param>
internal sealed class Repository(string grammar, Repository? parent)
{
    private readonly Dictionary<string, GrammarRule> _rules = new(StringComparer.Ordinal);

    /// <summary>
    /// The grammar's name.
    /// </summary>
    public string Grammar { get; } = grammar;

    /// <summary>
    /// Adds a rule.
    /// </summary>
    /// <param name="name">Its name.</param>
    /// <param name="rule">The rule.</param>
    public void Add(string name, GrammarRule rule) => _rules[name] = rule;

    /// <summary>
    /// Finds a rule here or further out.
    /// </summary>
    /// <param name="name">Its name.</param>
    /// <returns>Null when there is none.</returns>
    public GrammarRule? Find(string name) => _rules.GetValueOrDefault(name) ?? parent?.Find(name);
}
