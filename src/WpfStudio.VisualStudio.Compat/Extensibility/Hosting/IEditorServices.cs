using Microsoft.VisualStudio.Extensibility.Editor;

namespace Microsoft.VisualStudio.Extensibility.Hosting;

/// <summary>
/// The editors.
/// </summary>
internal interface IEditorServices
{
    Task<ITextViewSnapshot> GetActiveAsync(CancellationToken cancellationToken);

    Task<EditResponse> EditAsync(Action<IEditBatch> editorSource, CancellationToken cancellationToken);
}
