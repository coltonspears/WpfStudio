using ICSharpCode.AvalonEdit.Highlighting;
using WpfStudio.App.Controls.Editor.Grammars;
using WpfStudio.App.Features.Documents;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensions.Grammars;
using WpfStudio.Extensions.Grammars.Typing;

namespace WpfStudio.App.Features.Extensions.Languages;

/// <summary>
/// The types of files for which an extension has a grammar or says how they are typed.
/// </summary>
/// <param name="grammars">The grammars.</param>
/// <param name="kinds">What extensions call the kinds of files.</param>
public sealed class OfferedFileTypes(IGrammarCatalog grammars, IEnumerable<IFileKinds> kinds) : IFileTypeSource
{
    /// <inheritdoc/>
    public FileType? Find(string path)
    {
        var grammar = grammars.FindFor(path);
        var kind = kinds
            .Select(source => source.KindOf(path))
            .FirstOrDefault(name => name is not null);
        var rules = FindRules(grammar?.Scope) ?? FindRules(kind);
        var name = grammar?.Name ?? kind;
        if (name is null || (grammar is null && rules is null))
        {
            return null;
        }

        if (grammar is not null)
        {
            Register(grammar);
        }

        return new FileType(name, name, Highlighting: grammar?.Scope, Comment: CommentOf(rules)) { Rules = rules };
    }

    private LanguageRules? FindRules(string? language) => language is null ? null : grammars.FindRules(language);

    // Everything that shows code finds its colors by name there.
    private void Register(Grammar grammar)
    {
        if (HighlightingManager.Instance.GetDefinition(grammar.Scope) is not GrammarHighlighting known || !ReferenceEquals(known.Grammar, grammar))
        {
            HighlightingManager.Instance.RegisterHighlighting(grammar.Scope, [], new GrammarHighlighting(grammar, grammars.Find));
        }
    }

    private static string? CommentOf(LanguageRules? rules) => rules?.LineComment ?? (rules?.BlockComment?.Open == FileType.MarkupComment ? FileType.MarkupComment : null);
}
