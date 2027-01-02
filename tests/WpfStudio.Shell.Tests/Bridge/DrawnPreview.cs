using WpfStudio.Contracts;
using WpfStudio.Inspection.Protocol;
using WpfStudio.Runtime.Design;

namespace WpfStudio.Shell.Tests.Bridge;

/// <summary>
/// Draws every file as a window with a button, and knows the button's text. A test may hold the answer about the button back.
/// </summary>
internal sealed class DrawnPreview : IPreviewClient
{
    /// <summary>
    /// What the answers about elements wait for.
    /// </summary>
    public Task Inspecting { get; set; } = Task.CompletedTask;

    public event EventHandler<string>? Disconnected
    {
        add { }
        remove { }
    }

    public Task<PreviewSnapshot> RenderAsync(PreviewRequest request, CancellationToken cancellationToken = default) => Task.FromResult(new PreviewSnapshot(
        request.Version,
        true,
        [1, 2, 3],
        300,
        200,
        [
            new PreviewNode("window", null, null, "System.Windows.Window", null, new PreviewBounds(0, 0, 300, 200), new SourceLocation(request.Path, 0, 40, 1, 1), true),
            new PreviewNode("button", "window", "window", "System.Windows.Controls.Button", "Save", new PreviewBounds(10, 20, 80, 30), new SourceLocation(request.Path, 8, 20, 1, 9), true)
        ],
        [new PreviewDiagnostic("The property Titel was not found.", "Warning", 1, 12, "button", "Content", "binding")]));

    public async Task<PreviewInspection> InspectAsync(PreviewNodeRequest request, CancellationToken cancellationToken = default)
    {
        await Inspecting;

        return new PreviewInspection(
            request.Version,
            new PreviewNode(request.NodeId, null, null, "System.Windows.Controls.Button", "Save", null, null, true),
            [new PreviewProperty("Content", "System.Object", "Save", "Local", IsExpression: true, IsAnimated: false, IsCoerced: false, CanEdit: true, "Title", "Active")],
            []);
    }

    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public Task<PreviewHostSession> GetSessionAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<PreviewSurfaceResponse> UpdateSurfaceAsync(PreviewSurfaceRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<PreviewSurfaceHeartbeat> HeartbeatSurfaceAsync(PreviewSurfaceHeartbeatRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<PreviewSnapshot> CaptureAsync(PreviewCaptureRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<PreviewInspection> PickAsync(PreviewPickRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<PreviewEditResult> SetPropertyAsync(PreviewPropertyEdit request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<PreviewPropertyValidation> ValidatePropertyAsync(PreviewPropertyEdit request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<PreviewLayoutValidationResult> ValidateLayoutEditAsync(PreviewLayoutValidationRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<AppearanceResponse> GetAppearanceAsync(AppearanceRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<BindingSourceResponse> GetBindingSourceAsync(BindingSourceRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}
