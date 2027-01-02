using Microsoft.VisualStudio.Extensibility.Editor;
using Microsoft.VisualStudio.Extensibility.Hosting;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensions.Host.Documents;
using WpfStudio.Extensions.Host.Editing.Adapters;

namespace WpfStudio.Extensions.Host.NewModel.Editors;

/// <summary>
/// The editors for extensions.
/// </summary>
/// <param name="views">WpfStudio's editors.</param>
internal sealed class EditorFeatures(Lazy<ITextViews> views) : IEditorServices
{
    /// <inheritdoc/>
    public async Task<ITextViewSnapshot?> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

        return views.Value.Active is TextViewAdapter { View: { } view } ? new EditorState(view) : null;
    }

    /// <inheritdoc/>
    public async Task<EditResponse> EditAsync(Action<IEditBatch> editorSource, CancellationToken cancellationToken = default)
    {
        var batch = new EditBatch();
        editorSource(batch);
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
        var isDone = batch.Apply();

        return new EditResponse(isDone, isDone ? "" : "A part of the text is protected.");
    }
}
