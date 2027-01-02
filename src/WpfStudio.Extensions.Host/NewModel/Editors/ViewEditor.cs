using Microsoft.VisualStudio.Extensibility.Editor;

namespace WpfStudio.Extensions.Host.NewModel.Editors;

/// <summary>
/// Notes what an extension wants to select.
/// </summary>
/// <param name="batch">Takes it.</param>
/// <param name="state">The editor.</param>
internal sealed class ViewEditor(EditBatch batch, EditorState state) : ITextViewEditor
{
    /// <inheritdoc/>
    public void SetSelections(IEnumerable<Selection> selections) => batch.Select(state, [.. selections]);
}
