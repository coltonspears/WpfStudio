
namespace WpfStudio.Extensions.Grammars.Coloring;

/// <summary>
/// Names the parts of a file's lines by a grammar.
/// </summary>
public sealed class GrammarTokenizer
{
    // Files with such lines are made by programs. Nobody reads them for their colors.
    private const int LongestLine = 10_000;

    private readonly RuleLists _rules;

    /// <summary>
    /// Creates it.
    /// </summary>
    /// <param name="grammar">The grammar.</param>
    /// <param name="grammars">Finds other grammars that it refers to by their name.</param>
    public GrammarTokenizer(Grammar grammar, Func<string, Grammar?> grammars)
    {
        _rules = new RuleLists(grammar, grammars);
        var names = ScopePath.Add(null, grammar.Scope);
        Start = new LineState(null, grammar.Root, null, names, names);
    }

    /// <summary>
    /// What is open where nothing else is.
    /// </summary>
    public LineState Start { get; }

    /// <summary>
    /// Names the parts of a line.
    /// </summary>
    /// <param name="line">The line without its end.</param>
    /// <param name="before">What the line before ended with. Null for the first line.</param>
    public NamedLine Read(string line, LineState? before)
    {
        var open = before ?? Start;
        if (line.Length > LongestLine)
        {
            return new NamedLine([new ScopeSpan(0, line.Length, open.Inner)], open);
        }

        var spans = new SpanList(line.Length);

        // Many patterns look for the end of the line.
        var end = new LineRun(line + "\n", before is null, _rules, spans).Run(open);

        return new NamedLine(spans.Spans, end);
    }

    /// <summary>
    /// Finds the names of what would be typed after some text.
    /// </summary>
    /// <param name="text">The line up to there.</param>
    /// <param name="before">What the line before ended with. Null for the first line.</param>
    public ScopePath? NamesAfter(string text, LineState? before)
    {
        if (text.Length == 0)
        {
            return (before ?? Start).Inner;
        }

        // Right after the end of a comment or a text, nothing more is in it.
        var read = Read(text, before);
        var last = read.Spans.Last().Scopes;
        var isEnd = last is not null && last.Name.StartsWith("punctuation.definition.", StringComparison.Ordinal) && last.Name.Contains(".end", StringComparison.Ordinal);

        return isEnd ? read.End.Inner : last;
    }
}
