using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;

namespace WpfStudio.App.Controls.Editor.Grammars;

/// <summary>
/// Colors the lines of an editor, whoever describes the language.
/// </summary>
/// <param name="definition">The language.</param>
internal sealed class CodeColorizer(IHighlightingDefinition definition) : HighlightingColorizer(definition)
{
    private readonly IHighlightingDefinition _definition = definition;

    /// <inheritdoc/>
    protected override IHighlighter CreateHighlighter(TextView textView, TextDocument document) => _definition.Highlight(document);
}
