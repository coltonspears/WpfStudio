using WpfStudio.Contracts;
using WpfStudio.Core.Wpf;
using WpfStudio.Runtime.Design;

namespace WpfStudio.App.Features.Snapshots;

/// <summary>A render of a view for its snapshot: the picture, or why there is none.</summary>
public sealed record ViewSnapshotRender(byte[]? Png, string? Error = null);

/// <summary>Renders views to pictures for snapshots. One render at a time; a caller that wants more creates more.</summary>
public interface IViewSnapshotRenderer : IAsyncDisposable
{
    Task<ViewSnapshotRender> RenderAsync(PreviewRequest request, CancellationToken token);
}

/// <summary>
/// Renders through an isolated preview process of its own, the same host and the same request the designer uses, so a
/// snapshot looks exactly like the designer's preview of the view; the designer's own preview is never touched. The
/// process starts on the first render and stops when this is disposed.
/// </summary>
public sealed class PreviewViewSnapshotRenderer(TimeSpan? requestTimeout = null, string? hostPath = null) : IViewSnapshotRenderer
{
    private PreviewClient? _client;

    public async Task<ViewSnapshotRender> RenderAsync(PreviewRequest request, CancellationToken token)
    {
        _client ??= new PreviewClient(hostPath, requestTimeout);
        var snapshot = await _client.RenderAsync(await PreviewSampleCatalog.ApplyAsync(request, token).ConfigureAwait(false), token).ConfigureAwait(false);
        if (snapshot.Version != request.Version) return new(null, "The preview answered an earlier request. Compare again.");
        if (!snapshot.Success || snapshot.PngBytes is not { Length: > 0 } png)
            return new(null, snapshot.Status ?? snapshot.Diagnostics.FirstOrDefault()?.Message ?? "The view could not be rendered.");
        // The designer makes the same check: a picture of the wrong scenario must never be approved or compared.
        if (snapshot.Scenario?.Configuration != request.Scenario) return new(null, "The preview did not confirm the scenario. Build the project and compare again.");
        return new(png);
    }

    public async ValueTask DisposeAsync()
    {
        if (_client is { } client) { _client = null; await client.DisposeAsync().ConfigureAwait(false); }
    }
}
