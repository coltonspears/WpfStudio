using System.Diagnostics;
using WpfStudio.Contracts;

namespace WpfStudio.PreviewHost;

// The picture is drawn in software. For most views that takes a few milliseconds, but a wide shadow or blur costs time for every pixel
// it covers, and a window full of them takes longer to draw than to load. The editor mostly shows such a view smaller than it is.
public sealed partial class PreviewEngine
{
    private const double MinimumPictureScale = 0.1;

    /// <summary>A picture that takes longer than this at its whole size is drawn at the size it is shown at.</summary>
    internal TimeSpan CostlyPicture { get; set; } = TimeSpan.FromMilliseconds(100);

    /// <summary>The size the editor shows the picture at, and the size the last one was drawn at.</summary>
    private double _requestedPictureScale = 1, _pictureScale = 1;

    /// <summary>How long the whole picture of the file at <see cref="_picturePath"/> takes, judged by the last one. Zero until one was drawn.</summary>
    private TimeSpan _wholePicture;
    private string? _picturePath;

    private void RequestPicture(PreviewRequest request)
    {
        _requestedPictureScale = ValidPictureScale(request.PictureScale);
        if (string.Equals(_picturePath, request.Path, StringComparison.OrdinalIgnoreCase)) return;
        _picturePath = request.Path;
        _wholePicture = default;
    }

    private static double ValidPictureScale(double scale) => double.IsNaN(scale) ? 1 : Math.Min(1, Math.Max(MinimumPictureScale, scale));

    private byte[] DrawPicture()
    {
        _pictureScale = _wholePicture > CostlyPicture ? _requestedPictureScale : 1;
        var watch = Stopwatch.StartNew();
        var picture = _scene.CapturePng(_pictureScale);
        _wholePicture = TimeSpan.FromMilliseconds(watch.Elapsed.TotalMilliseconds / (_pictureScale * _pictureScale));
        return picture;
    }

    public Task<PreviewPicture> GetPictureAsync(PreviewPictureRequest request, CancellationToken cancellationToken) =>
        OnDispatcher(() =>
        {
            if (request.Version != _scene.Version || _scene.Viewport is null || _scene.Root is null)
                return Task.FromResult(new PreviewPicture(request.Version, null, 1));
            _requestedPictureScale = ValidPictureScale(request.PictureScale);
            var picture = DrawPicture();
            if (_rendered is { } rendered)
                _rendered = rendered with { Snapshot = rendered.Snapshot with { PngBytes = picture, PictureScale = _pictureScale } };
            return Task.FromResult(new PreviewPicture(request.Version, picture, _pictureScale));
        }, cancellationToken);
}
