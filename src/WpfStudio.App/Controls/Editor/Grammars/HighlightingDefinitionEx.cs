using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Highlighting;

namespace WpfStudio.App.Controls.Editor.Grammars;

/// <summary>
/// Creates what colors a text, whoever describes the language.
/// </summary>
internal static class HighlightingDefinitionEx
{
    /// <summary>
    /// Creates what colors a text.
    /// </summary>
    /// <param name="definition">The language.</param>
    /// <param name="document">The text.</param>
    public static IHighlighter Highlight(this IHighlightingDefinition definition, TextDocument document) =>
        definition is GrammarHighlighting grammar ? grammar.CreateHighlighter(document) : new DocumentHighlighter(document, definition);
}
