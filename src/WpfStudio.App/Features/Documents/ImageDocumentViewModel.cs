using System.IO;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.Updates;

namespace WpfStudio.App.Features.Documents;

/// <summary>An open image: the picture shown, how far it is enlarged, and what the file is.</summary>
public sealed partial class ImageDocumentViewModel(string path) : ObservableObject, IDocumentTab
{
    public const double MinimumZoom = 0.01, MaximumZoom = 32;
    private static readonly double[] ZoomSteps = [.01, .02, .05, .1, .17, .25, .33, .5, .67, .75, 1, 1.5, 2, 3, 4, 6, 8, 12, 16, 24, 32];

    private ImageFile? _file;
    private (DateTime Written, long Length)? _loaded;
    private int _load;
    private bool _settingFrames;

    public string FilePath { get; } = Path.GetFullPath(path);
    public string ContentId => FilePath;
    public string Title => Path.GetFileName(FilePath);

    [ObservableProperty]
    public partial bool IsPinned { get; set; }

    /// <summary>The folder relative to the workspace, as editors show it.</summary>
    [ObservableProperty]
    public partial string Location { get; set; } = "";

    /// <summary>The picture on show: frozen, so any thread and any view may use it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImage))]
    public partial BitmapSource? Image { get; private set; }

    public bool HasImage => Image is not null;

    /// <summary>An icon's sizes or a scan's pages; a single picture leaves nothing to choose.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFrames))]
    public partial IReadOnlyList<ImageFrame> Frames { get; private set; } = [];

    public bool HasFrames => Frames.Count > 1;

    [ObservableProperty]
    public partial ImageFrame? SelectedFrame { get; set; }

    /// <summary>Size, format and file length, for the bar above the picture.</summary>
    [ObservableProperty]
    public partial string Details { get; private set; } = "Loading…";

    /// <summary>Why there is no picture, or empty.</summary>
    [ObservableProperty]
    public partial string Error { get; private set; } = "";

    /// <summary>The file is gone; what is shown is the last that was read of it.</summary>
    [ObservableProperty]
    public partial bool IsMissing { get; private set; }

    /// <summary>Screen pixels per picture pixel. While the picture is fitted, the view sets it to what fits.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZoomLabel))]
    public partial double Zoom { get; private set; } = 1;

    /// <summary>The picture follows the size of its tab. A picture that fits already is shown in its own size, not enlarged.</summary>
    [ObservableProperty]
    public partial bool IsFitted { get; set; } = true;

    public string ZoomLabel => Zoom.ToString("P0", System.Globalization.CultureInfo.CurrentCulture);

    [RelayCommand]
    private void Fit() => IsFitted = true;

    [RelayCommand]
    private void ShowActualSize() => ZoomTo(1);

    [RelayCommand]
    private void ZoomIn() => ZoomTo(ZoomSteps.FirstOrDefault(step => step > Zoom * 1.001, MaximumZoom));

    [RelayCommand]
    private void ZoomOut() => ZoomTo(ZoomSteps.LastOrDefault(step => step < Zoom / 1.001, MinimumZoom));

    public void ZoomTo(double zoom)
    {
        IsFitted = false;
        Zoom = Math.Clamp(zoom, MinimumZoom, MaximumZoom);
    }

    /// <summary>
    /// Shows a file in quick look, which lies over the tab and has what a tab does not: the colour under the pointer, the
    /// picture's pack URI and XAML, and the other pictures of its folder. Given by whoever opens the tab.
    /// </summary>
    public Func<string, Task>? QuickLook { get; init; }

    [RelayCommand]
    private Task ShowQuickLookAsync() => QuickLook?.Invoke(FilePath) ?? Task.CompletedTask;

    /// <summary>The view's answer to <see cref="IsFitted"/>: how large the picture can be in the room there is.</summary>
    public void FitTo(double zoom)
    {
        if (IsFitted) Zoom = Math.Clamp(Math.Min(zoom, 1), MinimumZoom, MaximumZoom);
    }

    /// <summary>Reads the file, or reads it again. What is wrong with it is shown in its tab.</summary>
    public async Task LoadAsync(CancellationToken cancel)
    {
        var load = ++_load;
        try
        {
            var selected = SelectedFrame?.Label;
            // The time is taken before the content, so that a write in between is seen as a change and not missed.
            var (file, frame, image, stamp) = await Task.Run(() =>
            {
                var stamp = Stamp();
                var file = ImageFile.Read(FilePath);
                var frame = file.Frames.FirstOrDefault(frame => frame.Label == selected) ?? file.Frames[0];
                return (file, frame, file.Decode(frame), stamp);
            }, cancel);
            if (load != _load) return;
            _loaded = stamp;
            _file = file.Frames.Count > 1 ? file : null;
            _settingFrames = true;
            try
            {
                Frames = file.Frames;
                SelectedFrame = frame;
            }
            finally
            {
                _settingFrames = false;
            }
            Image = image;
            Error = "";
            IsMissing = false;
            Details = Describe(file, frame, image);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            if (load != _load) return;
            // Without a time to compare with, the next change or visit reads the file again.
            _loaded = null;
            _file = null;
            Image = null;
            Details = "";
            Error = exception.Message;
        }
    }

    /// <summary>Reads the file again when it is no longer the one on show.</summary>
    public async Task RefreshAsync(CancellationToken cancel)
    {
        var stamp = await Task.Run(Stamp, cancel);
        if (stamp is null)
        {
            IsMissing = true;
            return;
        }
        if (stamp == _loaded)
        {
            IsMissing = false;
            return;
        }
        await LoadAsync(cancel);
    }

    partial void OnSelectedFrameChanged(ImageFrame? value)
    {
        if (value is not null && !_settingFrames) ShowFrameCommand.Execute(value);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ShowFrameAsync(ImageFrame frame)
    {
        if (_file is not { } file) return;
        var load = ++_load;
        try
        {
            var image = await Task.Run(() => file.Decode(frame));
            if (load != _load) return;
            Image = image;
            Error = "";
            Details = Describe(file, frame, image);
        }
        catch (InvalidDataException exception)
        {
            if (load == _load)
            {
                Image = null;
                Details = "";
                Error = exception.Message;
            }
        }
    }

    /// <summary>The size is the shown picture's: a photograph taken with the camera on its side is stored lying down.</summary>
    private static string Describe(ImageFile file, ImageFrame frame, BitmapSource image) =>
        $"{image.PixelWidth} × {image.PixelHeight} · {frame.BitsPerPixel}-bit {file.Format} · {UpdateDownloader.FormatSize(file.Length)}" + (file.Note.Length > 0 ? " · " + file.Note : "");

    private (DateTime, long)? Stamp()
    {
        var info = new FileInfo(FilePath);
        return info.Exists ? (info.LastWriteTimeUtc, info.Length) : null;
    }
}
