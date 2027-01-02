using System.ComponentModel.Composition;
using ICSharpCode.AvalonEdit;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Editing.Buffers;

namespace WpfStudio.Extensions.Host.Editing.Defaults;

/// <summary>
/// Tells extensions how the lines of a file are indented.
/// </summary>
/// <param name="texts">The open files.</param>
/// <param name="options">What holds for texts that aren't open in an editor.</param>
[Export(typeof(IIndentationManagerService))]
[method: ImportingConstructor]
internal sealed class Indentations(OpenTexts texts, IEditorOptionsFactoryService options) : IIndentationManagerService
{
    /// <inheritdoc/>
    public void GetIndentation(ITextBuffer buffer, bool explicitFormat, out bool convertTabsToSpaces, out int tabSize, out int indentSize)
    {
        convertTabsToSpaces = UseSpacesForWhitespace(buffer, explicitFormat);
        tabSize = GetTabSize(buffer, explicitFormat);
        indentSize = GetIndentSize(buffer, explicitFormat);
    }

    /// <inheritdoc/>
    public bool UseSpacesForWhitespace(ITextBuffer buffer, bool explicitFormat) =>
        EditorOf(buffer)?.Options.ConvertTabsToSpaces ?? options.GetOptions(buffer).GetOptionValue(DefaultOptions.ConvertTabsToSpacesOptionId);

    /// <inheritdoc/>
    public int GetTabSize(ITextBuffer buffer, bool explicitFormat) =>
        EditorOf(buffer)?.Options.IndentationSize ?? options.GetOptions(buffer).GetOptionValue(DefaultOptions.TabSizeOptionId);

    /// <inheritdoc/>
    public int GetIndentSize(ITextBuffer buffer, bool explicitFormat) =>
        EditorOf(buffer)?.Options.IndentationSize ?? options.GetOptions(buffer).GetOptionValue(DefaultOptions.IndentSizeOptionId);

    private TextEditor? EditorOf(ITextBuffer buffer) => texts.Find(buffer)?.Editors.FirstOrDefault();
}
