using Microsoft.VisualStudio.Extensibility.Hosting;

namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// The editors.
/// </summary>
public sealed class EditorExtensibility : ExtensibilityPoint
{
    private readonly IEditorServices _editor;

    internal EditorExtensibility(IEditorServices editor)
    {
        _editor = editor;
    }

    public Task<EditResponse> EditAsync(Action<IEditBatch> editorSource, CancellationToken cancellationToken) => _editor.EditAsync(editorSource, cancellationToken);

    public Task<ITextViewSnapshot> GetActiveTextViewAsync(IClientContext clientContext, CancellationToken cancellationToken) => _editor.GetActiveAsync(cancellationToken);
}
