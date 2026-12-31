using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace WpfStudio.PreviewHost;

/// <summary>The objects of the current render and the hidden window that hosts them. Dispatcher-owned; every part of the engine reads this one instance.</summary>
internal sealed class PreviewScene
{
    private Window? _previewWindow;
    private volatile bool _isClosed;
    public long Version { get; set; }
    public int Width { get; set; } = 960;
    public int Height { get; set; } = 640;
    /// <summary>Device pixels per device-independent pixel in the captured picture: 1 unless a variant renders at another scale (WPF › Preview variants…).</summary>
    public double Scale { get; set; } = 1;
    public int PixelWidth => (int)Math.Ceiling(Width * Scale);
    public int PixelHeight => (int)Math.Ceiling(Height * Scale);
    public FrameworkElement? Root { get; set; }
    public PreviewDocument? Document { get; set; }
    public PreviewScenarioActivation? ScenarioActivation { get; set; }
    public HwndSource? Surface { get; private set; }
    public FrameworkElement? Viewport { get; private set; }
    public bool IsClosed { get => _isClosed; set => _isClosed = value; }

    /// <summary>Uses the root's explicit Width/Height (including applied design-time sizes) for the artboard.</summary>
    public void ApplyRootSize()
    {
        static int? Dimension(double value) => double.IsFinite(value) && value > 0 ? (int)Math.Ceiling(Math.Clamp(value, 32, 4096)) : null;
        if (Dimension(Root!.Width) is { } width) Width = width;
        if (Dimension(Root.Height) is { } height) Height = height;
    }

    public void Host()
    {
        if (Root is Window window)
        {
            _previewWindow = window;
            Viewport = window;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -32000; window.Top = -32000;
            window.Width = Width; window.Height = Height;
            window.WindowState = WindowState.Normal;
            window.SizeToContent = SizeToContent.Manual;
            window.ShowActivated = false; window.ShowInTaskbar = false; window.Topmost = false;
            window.WindowStyle = WindowStyle.None; window.ResizeMode = ResizeMode.NoResize;
            window.SourceInitialized += DrawHiddenSurfaceInSoftware;
            window.Show();
            // Keep the managed Window and its ancestor/resource scopes;
            // hide only its native surface after offscreen initialization.
            var handle = new WindowInteropHelper(window).Handle;
            PreviewNativeMethods.ShowWindow(handle, 0);
            Surface = HwndSource.FromHwnd(handle);
        }
        else
        {
            UIElement content = Root is Page page ? new Frame { Content = page, NavigationUIVisibility = System.Windows.Navigation.NavigationUIVisibility.Hidden } : Root!;
            Viewport = new Border { Width = Width, Height = Height, Background = Brushes.White, Child = content, ClipToBounds = true };
            // A real, hidden presentation source activates bindings, templates,
            // resource inheritance and Loaded without showing a second window.
            Surface = new HwndSource(new HwndSourceParameters("WpfStudio isolated preview")
            {
                Width = Width, Height = Height, WindowStyle = unchecked((int)0x80000000),
                PositionX = -32000, PositionY = -32000
            });
            ChooseRenderer(Surface, hardware: false);
            Surface.RootVisual = Viewport;
        }
    }

    /// <summary>
    /// Whether WPF may draw the preview's own window on the graphics card, as it does for any window. The window stays hidden until
    /// it is shown for interaction, and the picture is always drawn in software. Without this, the first picture of every render
    /// waited for a graphics surface that nobody sees.
    /// </summary>
    public void UseHardwareSurface(bool hardware) => ChooseRenderer(Surface, hardware);

    private static void ChooseRenderer(HwndSource? surface, bool hardware)
    {
        if (surface?.CompositionTarget is { } target) target.RenderMode = hardware ? RenderMode.Default : RenderMode.SoftwareOnly;
    }

    // A Window makes its native surface while it is being shown, so this is the first chance to choose, and still before anything is drawn.
    private static void DrawHiddenSurfaceInSoftware(object? sender, EventArgs args)
    {
        if (sender is not Window window) return;
        window.SourceInitialized -= DrawHiddenSurfaceInSoftware;
        ChooseRenderer(HwndSource.FromHwnd(new WindowInteropHelper(window).Handle), hardware: false);
    }

    public async Task SettleLayoutAsync(Dispatcher dispatcher)
    {
        if (Viewport is null) return;
        Viewport.Measure(new Size(Width, Height));
        Viewport.Arrange(new Rect(0, 0, Width, Height));
        Viewport.UpdateLayout();
        await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        Viewport.UpdateLayout();
    }

    /// <param name="pictureScale">The size of the picture, 1 being <see cref="PixelWidth"/> by <see cref="PixelHeight"/>.</param>
    public byte[] CapturePng(double pictureScale = 1)
    {
        // A smaller picture is stretched over the artboard, so the view has to fill it to the last pixel.
        int width = Math.Max(1, (int)Math.Round(PixelWidth * pictureScale)), height = Math.Max(1, (int)Math.Round(PixelHeight * pictureScale));
        var bitmap = new RenderTargetBitmap(width, height, 96 * Scale * width / PixelWidth, 96 * Scale * height / PixelHeight, PixelFormats.Pbgra32);
        bitmap.Render(Viewport);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    public void Close()
    {
        try
        {
            if (_previewWindow is not null)
            {
                var window = _previewWindow;
                _previewWindow = null;
                window.Close();
            }
        }
        finally
        {
            if (Surface is not null)
            {
                if (!Surface.IsDisposed) { Surface.RootVisual = null; Surface.Dispose(); }
                Surface = null;
            }
            if (Viewport is Border border) border.Child = null;
            Viewport = null;
            Root = null;
            Document = null;
            ScenarioActivation = null;
        }
    }
}
