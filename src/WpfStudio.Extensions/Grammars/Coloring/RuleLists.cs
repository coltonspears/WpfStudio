using WpfStudio.Extensions.Grammars.Rules;

namespace WpfStudio.Extensions.Grammars.Coloring;

/// <summary>
/// Finds the rules with patterns for each block, with everything that the block refers to.
/// </summary>
/// <param name="main">The grammar of the file.</param>
/// <param name="grammars">Finds other grammars.</param>
internal sealed class RuleLists(Grammar main, Func<string, Grammar?> grammars)
{
    private readonly Dictionary<IPartRule, IReadOnlyList<GrammarRule>> _lists = [];

    /// <summary>
    /// Finds the rules for the text in a block, each a <see cref="MatchRule"/> or a <see cref="BlockRule"/>.
    /// </summary>
    /// <param name="block">The block.</param>
    public IReadOnlyList<GrammarRule> For(IPartRule block)
    {
        if (!_lists.TryGetValue(block, out var rules))
        {
            var found = new List<GrammarRule>();
            Collect(block.Parts, found, []);
            _lists[block] = rules = found;
        }

        return rules;
    }

    // A rule that was met before is left out: it can't find anything that it didn't find the first time, and grammars refer to themselves.
    private void Collect(IEnumerable<GrammarRule> rules, List<GrammarRule> found, HashSet<GrammarRule> seen)
    {
        foreach (var rule in rules)
        {
            if (!seen.Add(rule))
            {
                continue;
            }

            switch (rule)
            {
                case IncludeRule include when Resolve(include) is { } target:
                    Collect([target], found, seen);
                    break;
                case GroupRule group:
                    Collect(group.Parts, found, seen);
                    break;
                case MatchRule or BlockRule:
                    found.Add(rule);
                    break;
            }
        }
    }

    private GrammarRule? Resolve(IncludeRule include)
    {
        switch (include.Target)
        {
            case "$base":
                return main.Root;
            case "$self":
                return Find(include.Repository.Grammar)?.Root;
            case ['#', .. var name]:
                return include.Repository.Find(name);
        }

        var parts = include.Target.Split('#', 2);
        var grammar = Find(parts[0]);

        return parts.Length == 1 ? grammar?.Root : grammar?.Repository.Find(parts[1]);
    }

    private Grammar? Find(string scope) => scope == main.Scope ? main : grammars(scope);
}
