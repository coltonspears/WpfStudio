using WpfStudio.Contracts;
using WpfStudio.PreviewHost.Demo;

namespace WpfStudio.PreviewHost;

/// <summary>Usage videos. A recording outlasts the request that starts it: the caller asks how far it is, and the view stays usable meanwhile.</summary>
public sealed partial class PreviewEngine
{
    private volatile DemoRecording? _demo;

    public Task<PreviewDemoDescription> DescribeDemoAsync(PreviewCaptureRequest request, CancellationToken cancellationToken) =>
        OnDispatcher(() => Task.FromResult(request.Version == _scene.Version && _scene.Viewport is not null
            ? new DemoTargets(_scene).Describe()
            : new PreviewDemoDescription(request.Version, false, Error: "The preview changed or is unavailable. Render the view again.")), cancellationToken);

    public Task<PreviewDemoStatus> StartDemoAsync(PreviewDemoRequest request, CancellationToken cancellationToken) =>
        OnDispatcher(() =>
        {
            string? problem = request.Version != _scene.Version || _scene.Viewport is null ? "The preview changed or is unavailable. Render the view again."
                : _demo is { Status.Stage: PreviewDemoStage.Recording } ? "The view is being recorded already."
                : DemoRecording.Problem(request);
            if (problem is not null) return Task.FromResult(new PreviewDemoStatus(PreviewDemoStage.Failed, Error: problem));
            // A recording works the view as a user would.
            _rendered = null;
            var recording = new DemoRecording(_scene, request);
            _demo = recording;
            recording.Start();
            return Task.FromResult(recording.Status);
        }, cancellationToken);

    // Answered without waiting for another request, or for the view.
    public Task<PreviewDemoStatus> GetDemoAsync(CancellationToken cancellationToken) =>
        Task.FromResult(_demo?.Status ?? new PreviewDemoStatus(PreviewDemoStage.None));

    public async Task<PreviewDemoStatus> StopDemoAsync(bool keep, CancellationToken cancellationToken)
    {
        if (_demo is not { } recording) return new(PreviewDemoStage.None);
        var completion = await _dispatcher.InvokeAsync(() =>
        {
            recording.Stop(keep);
            return recording.Completion;
        }).Task.ConfigureAwait(false);
        await completion.ConfigureAwait(false);
        return recording.Status;
    }
}
