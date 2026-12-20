using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.Files.QuickLook;

namespace WpfStudio.App.Features.QuickLook;

/// <summary>What quick look needs from the shell.</summary>
public interface IQuickLookHost
{
    IClipboardService Clipboard { get; }
    IDesktopService Desktop { get; }
    void ReportStatus(string status);
    /// <summary>The pack URI a project's XAML names the file by; null, with the reason in <paramref name="problem"/>, when it has none.</summary>
    string? PackUri(string path, out string problem);
    /// <summary>Opens the file in the text editor even though it is binary.</summary>
    Task OpenAsTextAsync(string path);
    /// <summary>The overlay opened or closed.</summary>
    void QuickLookOpenChanged();
}

/// <summary>The backdrop behind a picture: a checkerboard shows transparency; dark and light show how it looks on either theme.</summary>
public enum QuickLookBackdrop { Checkerboard, Dark, Light }

/// <summary>
/// Quick look: a picture or another binary file the editor cannot open, shown in an overlay. A picture is decoded off the
/// UI thread into frozen bitmaps, one per frame (the sizes of an icon, the frames of a GIF, the pages of a TIFF), and shown
/// fitted to the window, zoomable and pannable, with its size, resolution and pixel format. Any other binary file shows
/// the hex of its first 64 KB and what its first bytes say it is. Left and Right move to the previous and next picture of
/// the folder without closing.
/// </summary>
public sealed partial class QuickLookViewModel(IQuickLookHost host) : ObservableObject
{
    private CancellationTokenSource? _loading;
    private IReadOnlyList<string> _siblings = [];
    private double _viewportWidth, _viewportHeight;
    private long _length;
    private string _typeDescription = "";
    private int _fileFrameCount;

    /// <summary>For tests: a stand-in for the Windows clipboard and file associations.</summary>
    public IQuickLookDesktop Windows { get; set; } = QuickLookDesktop.Shared;

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    partial void OnIsOpenChanged(bool value) => host.QuickLookOpenChanged();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FileName), nameof(Folder), nameof(CanOpenInDefaultApp))]
    public partial string Path { get; set; } = "";

    public string FileName => System.IO.Path.GetFileName(Path);
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>True while a picture is shown; false for the hex view.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpenInDefaultApp))]
    public partial bool IsPicture { get; set; }

    [ObservableProperty]
    public partial bool IsHex { get; set; }

    /// <summary>Why the picture is not shown: a decoding error, or a file too large to decode. Empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string Message { get; set; } = "";

    public bool HasMessage => Message.Length > 0;

    /// <summary>"PNG image · 1.2 KB", then the picture's facts when it is decoded.</summary>
    [ObservableProperty]
    public partial string Info { get; set; } = "";

    /// <summary>"3 of 12" among the pictures of the folder.</summary>
    [ObservableProperty]
    public partial string PositionText { get; set; } = "";

    public ObservableCollection<QuickLookFrame> Frames { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFrames))]
    public partial int FrameCount { get; set; }

    /// <summary>The frame list shows only when there is more than one frame to choose.</summary>
    public bool HasFrames => FrameCount > 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Image), nameof(DisplayWidth), nameof(DisplayHeight))]
    public partial QuickLookFrame? SelectedFrame { get; set; }

    partial void OnSelectedFrameChanged(QuickLookFrame? value)
    {
        UpdateInfo();
        if (IsFit) Refit();
    }

    public BitmapSource? Image => SelectedFrame?.Image;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayWidth), nameof(DisplayHeight), nameof(ZoomText), nameof(IsMagnified))]
    public partial double Zoom { get; set; } = 1;

    /// <summary>The picture follows the window's size until the user zooms.</summary>
    [ObservableProperty]
    public partial bool IsFit { get; set; } = true;

    public string ZoomText => QuickLookZoom.Percent(Zoom);
    /// <summary>Above 100% pixels are shown as squares, not blurred, so a 16 × 16 icon can be inspected.</summary>
    public bool IsMagnified => Zoom > 1.0001;
    /// <summary>The picture's size on screen: one pixel of the file per device-independent pixel at 100%, whatever its DPI.</summary>
    public double DisplayWidth => (SelectedFrame?.PixelWidth ?? 0) * Zoom;
    public double DisplayHeight => (SelectedFrame?.PixelHeight ?? 0) * Zoom;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCheckerboard), nameof(IsDark), nameof(IsLight))]
    public partial QuickLookBackdrop Backdrop { get; set; }

    public bool IsCheckerboard
    {
        get => Backdrop == QuickLookBackdrop.Checkerboard;
        set
        {
            if (value) Backdrop = QuickLookBackdrop.Checkerboard;
        }
    }

    public bool IsDark
    {
        get => Backdrop == QuickLookBackdrop.Dark;
        set
        {
            if (value) Backdrop = QuickLookBackdrop.Dark;
        }
    }

    public bool IsLight
    {
        get => Backdrop == QuickLookBackdrop.Light;
        set
        {
            if (value) Backdrop = QuickLookBackdrop.Light;
        }
    }

    /// <summary>"x 12, y 4" under the pointer, empty when the pointer is off the picture.</summary>
    [ObservableProperty]
    public partial string PointerText { get; set; } = "";

    /// <summary>The colour under the pointer as XAML writes it; a click copies it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPointerColor))]
    public partial string PointerColor { get; set; } = "";

    [ObservableProperty]
    public partial Brush? PointerBrush { get; set; }

    public bool HasPointerColor => PointerColor.Length > 0;

    [ObservableProperty]
    public partial IReadOnlyList<QuickLookHexRow> HexRows { get; set; } = [];

    /// <summary>"Showing the first 64 KB of 3.4 MB", or empty when the whole file is shown.</summary>
    [ObservableProperty]
    public partial string HexNote { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpenAsText))]
    public partial bool IsSmallEnoughForText { get; set; }

    /// <summary>A binary file up to the editor's size limit can still be opened as text.</summary>
    public bool CanOpenAsText => IsHex && IsSmallEnoughForText;
    partial void OnIsHexChanged(bool value) => OnPropertyChanged(nameof(CanOpenAsText));
    /// <summary>Only pictures, PDF documents and fonts are handed to their app: anything else might be a program that would run.</summary>
    public bool CanOpenInDefaultApp => Path.Length > 0 && QuickLookFileTypes.OpensInViewer(Path);

    /// <summary>Shows a file, replacing what is shown. Completes when it is decoded or its bytes are read.</summary>
    public async Task ShowAsync(string path)
    {
        path = System.IO.Path.GetFullPath(path);
        _loading?.Cancel();
        _loading?.Dispose();
        var loading = _loading = new CancellationTokenSource();
        Clear();
        Path = path;
        IsOpen = true;
        IsLoading = true;
        try
        {
            var content = await Task.Run(() => InspectAsync(path, loading.Token), loading.Token);
            if (loading.IsCancellationRequested || !ReferenceEquals(loading, _loading)) return;
            Apply(content);
        }
        catch (OperationCanceledException) when (loading.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(loading, _loading)) IsLoading = false;
        }
    }

    private sealed record Content(long Length, QuickLookFileType Type, bool IsPicture, IReadOnlyList<QuickLookFrame> Frames, string Message,
        IReadOnlyList<QuickLookHexRow> Rows, QuickLookAssemblyInfo? Assembly, IReadOnlyList<string> Siblings, int FileFrameCount = 0);

    /// <summary>Everything that touches the disk or decodes, on a worker thread.</summary>
    private static async Task<Content> InspectAsync(string path, CancellationToken cancellationToken)
    {
        var file = new FileInfo(path);
        if (!file.Exists) return new(0, QuickLookFileType.Unknown, false, [], "The file no longer exists.", [], null, []);
        var picture = QuickLookFileTypes.IsImage(path);
        IReadOnlyList<string> siblings = [];
        try
        {
            if (picture && file.DirectoryName is { } folder) siblings = QuickLookSiblings.Images(Directory.EnumerateFiles(folder));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        try
        {
            byte[] start;
            await using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous))
            {
                start = new byte[(int)Math.Min(stream.Length, QuickLookHex.WindowLength)];
                await stream.ReadExactlyAsync(start, cancellationToken).ConfigureAwait(false);
            }
            var type = QuickLookFileTypes.Detect(start.AsSpan(0, Math.Min(start.Length, QuickLookFileTypes.HeaderLength)), path);
            if (picture)
            {
                if (file.Length > QuickLookImageLoader.MaximumDecodedFileBytes)
                    return new(file.Length, type, true, [], $"Pictures over {QuickLookFormat.Size(QuickLookImageLoader.MaximumDecodedFileBytes)} are not decoded. Open it in its own app to see it.", [], null, siblings);
                try
                {
                    var bytes = await QuickLookImageLoader.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
                    var frames = QuickLookImageLoader.Decode(bytes, QuickLookImageLoader.MaximumSide, cancellationToken, out var frameCount);
                    return new(file.Length, type, true, frames, "", [], null, siblings, frameCount);
                }
                catch (Exception exception) when (exception is NotSupportedException or FileFormatException or InvalidDataException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException or OverflowException)
                {
                    return new(file.Length, type, true, [], "This picture could not be decoded: " + exception.Message, [], null, siblings);
                }
            }
            QuickLookAssemblyInfo? assembly = null;
            if (type.Family == QuickLookFamily.Program && start.Length >= 2)
            {
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                assembly = QuickLookFileTypes.ReadAssembly(stream);
            }
            return new(file.Length, type, false, [], "", QuickLookHex.Rows(start), assembly, siblings);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new(file.Length, QuickLookFileType.Unknown, picture, [], "The file could not be read: " + exception.Message, [], null, siblings);
        }
    }

    private void Apply(Content content)
    {
        _length = content.Length;
        _siblings = content.Siblings;
        PositionText = QuickLookSiblings.Position(_siblings, Path);
        _typeDescription = content.Assembly is { } assembly
            ? ".NET assembly " + assembly.Name + " " + assembly.Version + (assembly.TargetFramework.Length > 0 ? " · " + assembly.TargetFramework : "") + " · " + assembly.Architecture
            : content.Type.Description;
        Message = content.Message;
        IsPicture = content.IsPicture;
        IsHex = !content.IsPicture;
        HexRows = content.Rows;
        HexNote = !content.IsPicture && content.Length > QuickLookHex.WindowLength
            ? $"Showing the first {QuickLookFormat.Size(QuickLookHex.WindowLength)} of {QuickLookFormat.Size(content.Length)}" : "";
        IsSmallEnoughForText = content.Length <= 16 * 1024 * 1024;
        _fileFrameCount = content.FileFrameCount;
        // An icon's sizes are listed smallest first, whatever order the file or the decoder has them in (Windows' own
        // decoder does not keep the file's). The frames of a GIF or TIFF keep their order.
        var isIcon = Path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase);
        IEnumerable<QuickLookFrame> listed = isIcon ? content.Frames.OrderBy(frame => (long)frame.PixelWidth * frame.PixelHeight).ThenBy(frame => frame.BitsPerPixel) : content.Frames;
        foreach (var frame in listed) Frames.Add(frame);
        FrameCount = Frames.Count;
        IsFit = true;
        // An icon opens on its largest size; a GIF or TIFF on its first frame.
        SelectedFrame = isIcon
            ? Frames.OrderByDescending(frame => (long)frame.PixelWidth * frame.PixelHeight).ThenByDescending(frame => frame.BitsPerPixel).FirstOrDefault()
            : Frames.FirstOrDefault();
        UpdateInfo();
    }

    private void UpdateInfo()
    {
        var parts = new List<string> { _typeDescription, QuickLookFormat.Size(_length) };
        if (SelectedFrame is { } frame)
        {
            parts.Add(QuickLookFormat.Pixels(frame.PixelWidth, frame.PixelHeight) + " pixels" + (frame.IsReduced ? " (shown reduced)" : ""));
            parts.Add(frame.DpiText);
            parts.Add(frame.Format.ToString() + ", " + frame.BitsPerPixel.ToString(System.Globalization.CultureInfo.InvariantCulture) + " bits per pixel");
            var noun = Path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) ? " sizes" : " frames";
            if (_fileFrameCount > FrameCount)
                parts.Add(FrameCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " of " + _fileFrameCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + noun + " shown");
            else if (FrameCount > 1) parts.Add(FrameCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + noun);
        }
        Info = string.Join(" · ", parts.Where(part => part.Length > 0));
    }

    private void Clear()
    {
        Frames.Clear();
        FrameCount = 0;
        SelectedFrame = null;
        HexRows = [];
        HexNote = "";
        Message = "";
        Info = "";
        PositionText = "";
        IsPicture = false;
        IsHex = false;
        IsSmallEnoughForText = false;
        PointerText = "";
        PointerColor = "";
        PointerBrush = null;
        _typeDescription = "";
        _length = 0;
        _fileFrameCount = 0;
    }

    // ------------------------------------------------------------------ Zoom and pointer (called by the view)

    /// <summary>The view's visible area changed; a fitted picture follows it.</summary>
    public void SetViewport(double width, double height)
    {
        _viewportWidth = width;
        _viewportHeight = height;
        if (IsFit) Refit();
    }

    private void Refit()
    {
        if (SelectedFrame is { } frame) Zoom = QuickLookZoom.Fit(frame.PixelWidth, frame.PixelHeight, _viewportWidth, _viewportHeight);
    }

    [RelayCommand]
    private void ZoomIn()
    {
        IsFit = false;
        Zoom = QuickLookZoom.In(Zoom);
    }

    [RelayCommand]
    private void ZoomOut()
    {
        IsFit = false;
        Zoom = QuickLookZoom.Out(Zoom);
    }

    [RelayCommand]
    private void Fit()
    {
        IsFit = true;
        Refit();
    }

    [RelayCommand]
    private void ActualSize()
    {
        IsFit = false;
        Zoom = 1;
    }

    /// <summary>The pointer is over pixel (<paramref name="x"/>, <paramref name="y"/>) of the file's picture, whose colour is <paramref name="color"/>.</summary>
    public void PointAt(int x, int y, Color? color)
    {
        PointerText = $"x {x}, y {y}";
        if (color is { } value)
        {
            PointerColor = QuickLookFormat.Color(value.A, value.R, value.G, value.B);
            var brush = new SolidColorBrush(value);
            brush.Freeze();
            PointerBrush = brush;
        }
        else
        {
            PointerColor = "";
            PointerBrush = null;
        }
    }

    public void ClearPointer()
    {
        PointerText = "";
        PointerColor = "";
        PointerBrush = null;
    }

    // ------------------------------------------------------------------ Commands

    [RelayCommand]
    private void Close()
    {
        _loading?.Cancel();
        IsOpen = false;
        // Decoded pictures can be large; nothing is kept once the overlay is gone.
        Clear();
        _siblings = [];
    }

    [RelayCommand]
    private Task NextAsync() => MoveAsync(1);

    [RelayCommand]
    private Task PreviousAsync() => MoveAsync(-1);

    private async Task MoveAsync(int step)
    {
        if (!IsOpen || !IsPicture) return;
        if (QuickLookSiblings.Neighbour(_siblings, Path, step) is not { } next)
        {
            host.ReportStatus(_siblings.Count < 2 ? "This is the only picture in its folder" : step > 0 ? "This is the last picture in the folder" : "This is the first picture in the folder");
            return;
        }
        await ShowAsync(next);
    }

    [RelayCommand]
    private void CopyPackUri()
    {
        if (host.PackUri(Path, out var problem) is not { } uri)
        {
            host.ReportStatus(problem);
            return;
        }
        Copy(uri, "Copied " + uri);
    }

    [RelayCommand]
    private void CopyXaml()
    {
        if (host.PackUri(Path, out var problem) is not { } uri)
        {
            host.ReportStatus(problem);
            return;
        }
        var xaml = $"<Image Source=\"{uri}\" />";
        Copy(xaml, "Copied " + xaml);
    }

    [RelayCommand]
    private void CopyImage()
    {
        if (Image is not { } image)
        {
            host.ReportStatus("There is no picture to copy");
            return;
        }
        host.ReportStatus(Windows.TrySetImage(image) ? "Copied the picture" : "The clipboard is in use by another application. Try again.");
    }

    [RelayCommand]
    private void CopyColor()
    {
        if (PointerColor.Length == 0) return;
        Copy(PointerColor, "Copied " + PointerColor);
    }

    [RelayCommand]
    private void ShowInFolder()
    {
        if (Path.Length > 0) host.Desktop.Reveal(Path);
    }

    [RelayCommand]
    private void OpenInDefaultApp()
    {
        if (!CanOpenInDefaultApp)
        {
            host.ReportStatus("Only pictures, PDF documents and fonts are opened in their own app from here");
            return;
        }
        try
        {
            Windows.OpenWithDefaultApp(Path);
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            host.ReportStatus("Windows could not open " + FileName + ": " + exception.Message);
        }
    }

    [RelayCommand]
    private async Task OpenAsTextAsync()
    {
        if (!CanOpenAsText) return;
        var path = Path;
        Close();
        await host.OpenAsTextAsync(path);
    }

    private void Copy(string text, string status) =>
        host.ReportStatus(host.Clipboard.TrySetText(text) ? status : "The clipboard is in use by another application. Try again.");
}
