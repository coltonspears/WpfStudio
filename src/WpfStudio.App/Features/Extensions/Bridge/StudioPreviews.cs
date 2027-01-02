using WpfStudio.Bridge.Xaml;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.Features.Extensions.Bridge;

/// <summary>
/// Pictures of XAML files, for extensions. They come from the same place as those for coding agents.
/// </summary>
/// <param name="views">Draws the files.</param>
internal sealed class StudioPreviews(IWpfHost views) : IXamlPreviews
{
    // For views that don't say themselves how large they want to be.
    private const double UsualWidth = 800;
    private const double UsualHeight = 600;

    /// <inheritdoc/>
    public async Task<XamlPreview> DrawAsync(XamlPreviewRequest request, CancellationToken cancellationToken = default)
    {
        var call = new WpfRenderCall(
            request.Path,
            request.Width ?? UsualWidth,
            request.Height ?? UsualHeight,
            SizeToRoot: request is { Width: null, Height: null },
            request.Scenario,
            XamlPreviewMode.Source);
        var drawn = await views.RenderAsync(call, cancellationToken);

        var problems = drawn.Snapshot.Diagnostics.Select(diagnostic => diagnostic.Message).ToList();

        // Without a picture there is no size either: what the snapshot says then is the size that was asked for.
        return drawn.Snapshot.PngBytes is { Length: > 0 } picture
            ? new XamlPreview(picture, drawn.Snapshot.PixelWidth, drawn.Snapshot.PixelHeight, drawn.Scenarios, problems)
            : new XamlPreview([], Width: 0, Height: 0, drawn.Scenarios, problems);
    }
}
