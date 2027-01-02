using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;

namespace WpfStudio.App.Controls.Editor.Grammars;

/// <summary>
/// An editor that can also color languages by the grammars of extensions.
/// </summary>
public class CodeEditor : TextEditor
{
    /// <inheritdoc/>
    protected override IVisualLineTransformer CreateColorizer(IHighlightingDefinition highlightingDefinition) => new CodeColorizer(highlightingDefinition);
}
