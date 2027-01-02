using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Highlighting;
using WpfStudio.Extensions.Grammars;
using WpfStudio.Extensions.Grammars.Coloring;

namespace WpfStudio.App.Controls.Editor.Grammars;

/// <summary>
/// Colors a language by a grammar of an extension. The editor library knows it by name as it knows its own languages, but its rules are
/// not ones that the library could use.
/// </summary>
/// <param name="grammar">The grammar.</param>
/// <param name="grammars">Finds other grammars that it refers to.</param>
internal sealed class GrammarHighlighting(Grammar grammar, Func<string, Grammar?> grammars) : IHighlightingDefinition
{
    private readonly GrammarTokenizer _tokenizer = new(grammar, grammars);

    /// <summary>
    /// The grammar.
    /// </summary>
    public Grammar Grammar { get; } = grammar;

    /// <inheritdoc/>
    public string Name => Grammar.Scope;

    /// <inheritdoc/>
    public HighlightingRuleSet MainRuleSet { get; } = new();

    /// <inheritdoc/>
    public IEnumerable<HighlightingColor> NamedHighlightingColors => [];

    /// <inheritdoc/>
    public IDictionary<string, string> Properties { get; } = new Dictionary<string, string>();

    /// <summary>
    /// Creates what colors a text.
    /// </summary>
    /// <param name="document">The text.</param>
    public GrammarHighlighter CreateHighlighter(TextDocument document) => new(document, _tokenizer);

    /// <inheritdoc/>
    public HighlightingColor? GetNamedColor(string name) => null;

    /// <inheritdoc/>
    public HighlightingRuleSet? GetNamedRuleSet(string name) => null;
}
