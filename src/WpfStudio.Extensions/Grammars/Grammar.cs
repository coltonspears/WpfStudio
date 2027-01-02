using WpfStudio.Extensions.Grammars.Rules;

namespace WpfStudio.Extensions.Grammars;

/// <summary>
/// Says how the words of a language are found.
/// </summary>
public sealed class Grammar
{
    /// <summary>
    /// Creates a grammar.
    /// </summary>
    /// <param name="scope">Its name for other grammars, such as "source.foo".</param>
    internal Grammar(string scope)
    {
        Scope = scope;
        Repository = new Repository(scope, null);
    }

    /// <summary>
    /// Its name for other grammars, such as "source.foo".
    /// </summary>
    public string Scope { get; }

    /// <summary>
    /// The language's name for people.
    /// </summary>
    public string Name { get; internal init; } = "";

    /// <summary>
    /// The ends of the names of its files, without a dot, or whole names.
    /// </summary>
    public IReadOnlyList<string> FileTypes { get; internal init; } = [];

    /// <summary>
    /// Its rules.
    /// </summary>
    internal GroupRule Root { get; set; } = new();

    /// <summary>
    /// Its named rules.
    /// </summary>
    internal Repository Repository { get; }
}
