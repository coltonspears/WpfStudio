namespace WpfStudio.Extensions.Grammars.Rules;

/// <summary>
/// Stands for rules that are elsewhere.
/// </summary>
/// <param name="target">Where: "#name", "$self", "$base", or another grammar with or without "#name".</param>
/// <param name="repository">The repository that names refer to.</param>
internal sealed class IncludeRule(string target, Repository repository) : GrammarRule
{
    /// <summary>
    /// Where the rules are.
    /// </summary>
    public string Target { get; } = target;

    /// <summary>
    /// The repository that names refer to.
    /// </summary>
    public Repository Repository { get; } = repository;
}
