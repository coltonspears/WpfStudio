using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfStudio.Contracts;

namespace WpfStudio.PreviewHost.Demo;

/// <summary>Draws the frames of a usage video: the view on a quiet background, with a pointer, what it points at and a caption.</summary>
internal sealed class DemoFrames
{
    private static readonly Geometry Arrow = Geometry.Parse("M0,0 L0,17.5 L4.2,13.6 L7,20 L10,18.7 L7.3,12.5 L13,12.2 Z");
    private readonly PreviewScene _scene;
    private readonly DemoTargets _targets;
    private readonly PreviewDemoRequest _request;
    private readonly double _unit;
    private readonly RenderTargetBitmap _frame, _view;
    private readonly DrawingGroup _background = new();
    private readonly byte[] _pixels, _viewPixels;
    private byte[] _lastView;
    private bool _drawn;

    public DemoFrames(PreviewScene scene, DemoTargets targets, PreviewDemoRequest request)
    {
        _scene = scene;
        _targets = targets;
        _request = request;
        // Sizes are designed for a video 720 pixels high.
        _unit = request.Height / 720d;
        double side = 28 * _unit, top = (request.Title is { Length: > 0 } ? 60 : 28) * _unit, bottom = (request.Captions ? 104 : 28) * _unit;
        double width = request.Width - 2 * side, height = request.Height - top - bottom;
        // Enlarged, a small control is easier to see; more than twice would look like another control.
        Scale = Math.Min(2 * _unit, Math.Min(width / scene.Width, height / scene.Height));
        int viewWidth = Math.Max(1, (int)Math.Round(scene.Width * Scale)), viewHeight = Math.Max(1, (int)Math.Round(scene.Height * Scale));
        View = new Rect(Math.Round((request.Width - viewWidth) / 2d), Math.Round(top + (height - viewHeight) / 2), viewWidth, viewHeight);
        _view = new RenderTargetBitmap(viewWidth, viewHeight, 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        _frame = new RenderTargetBitmap(request.Width, request.Height, 96, 96, PixelFormats.Pbgra32);
        _pixels = new byte[request.Width * request.Height * 4];
        _viewPixels = new byte[viewWidth * viewHeight * 4];
        _lastView = new byte[_viewPixels.Length];
        DrawBackground();
    }

    /// <summary>Video pixels per unit of the view.</summary>
    public double Scale { get; }
    /// <summary>Where the view is in the frame.</summary>
    public Rect View { get; }
    /// <summary>The pointer's place in the view, or null while there is none.</summary>
    public Point? Pointer { get; set; }
    /// <summary>What the step is about, in the view's units, outlined.</summary>
    public Rect? Outline { get; set; }
    /// <summary>How far the ring of a click has spread, from 0 to 1; 0 is no click.</summary>
    public double Ripple { get; set; }
    public string Caption { get; set; } = "";
    public string Step { get; set; } = "";

    private void DrawBackground()
    {
        using var context = _background.Open();
        var from = _request.Dark ? Color.FromRgb(0x23, 0x27, 0x30) : Color.FromRgb(0xEE, 0xF1, 0xF6);
        var to = _request.Dark ? Color.FromRgb(0x14, 0x16, 0x1B) : Color.FromRgb(0xD9, 0xE0, 0xEA);
        context.DrawRectangle(new LinearGradientBrush(from, to, 90), null, new Rect(0, 0, _request.Width, _request.Height));
        // A soft shadow from a few translucent layers: an effect would be drawn anew in every frame.
        for (int layer = 10; layer > 0; layer--)
        {
            var spread = Rect.Inflate(View, layer * 1.6 * _unit, layer * 1.6 * _unit);
            spread.Offset(0, 4 * _unit);
            context.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb((byte)(_request.Dark ? 14 : 7), 0, 0, 0)), null, spread, 10 * _unit, 10 * _unit);
        }
        if (_request.Title is { Length: > 0 } title)
        {
            var text = Text(title, 21, FontWeights.SemiBold, _request.Dark ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x1D, 0x26, 0x33)), _request.Width - 80 * _unit, 1);
            context.DrawText(text, new Point((_request.Width - text.WidthIncludingTrailingWhitespace) / 2, 18 * _unit));
        }
    }

    private FormattedText Text(string text, double size, FontWeight weight, Brush brush, double width, int lines) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal), size * _unit, brush, 1)
        {
            MaxTextWidth = width,
            MaxLineCount = lines,
            Trimming = TextTrimming.CharacterEllipsis
        };

    /// <summary>Takes the view as it is now. False when it looks exactly as it did the last time.</summary>
    public bool Capture()
    {
        _view.Clear();
        _view.Render(_scene.Viewport!);
        // A popup is a window of its own, drawn over the view and past its edge.
        _popups = [.. _targets.Popups().Select(popup => Draw(popup)).OfType<(BitmapSource, Rect)>()];
        _view.CopyPixels(_viewPixels, _view.PixelWidth * 4, 0);
        bool changed = !_drawn || _popups.Length > 0 || _hadPopups || !Same(_viewPixels, _lastView);
        _hadPopups = _popups.Length > 0;
        if (changed) Buffer.BlockCopy(_viewPixels, 0, _lastView, 0, _viewPixels.Length);
        return changed;
    }

    private (BitmapSource Image, Rect Bounds)[] _popups = [];
    private bool _hadPopups;

    private (BitmapSource, Rect)? Draw(FrameworkElement popup)
    {
        var size = popup.RenderSize;
        int width = (int)Math.Ceiling(size.Width * Scale), height = (int)Math.Ceiling(size.Height * Scale);
        if (width < 1 || height < 1 || width > 4096 || height > 4096) return null;
        var image = new RenderTargetBitmap(width, height, 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        image.Render(popup);
        var place = _targets.PopupPosition(popup, Pointer);
        var bounds = new Rect(View.X + place.X * Scale, View.Y + place.Y * Scale, width, height);
        bounds.X = Math.Max(0, Math.Min(bounds.X, _request.Width - width));
        bounds.Y = Math.Max(0, Math.Min(bounds.Y, _request.Height - height));
        return (image, bounds);
    }

    private static bool Same(byte[] first, byte[] second)
    {
        for (int index = 0; index + 8 <= first.Length; index += 8)
            if (BitConverter.ToInt64(first, index) != BitConverter.ToInt64(second, index)) return false;
        return true;
    }

    /// <summary>The frame with the view last captured, as BGRA rows from the top.</summary>
    public byte[] Draw()
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawDrawing(_background);
            context.DrawImage(_view, View);
            context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(40, _request.Dark ? (byte)255 : (byte)0, _request.Dark ? (byte)255 : (byte)0, _request.Dark ? (byte)255 : (byte)0)), 1), View);
            foreach (var (image, bounds) in _popups) context.DrawImage(image, bounds);
            if (Outline is { IsEmpty: false } outline) DrawOutline(context, outline);
            if (Pointer is { } pointer) DrawPointer(context, ToFrame(pointer));
            if (_request.Captions && Caption.Length > 0) DrawCaption(context);
        }
        _frame.Clear();
        _frame.Render(visual);
        _frame.CopyPixels(_pixels, _request.Width * 4, 0);
        _drawn = true;
        return _pixels;
    }

    private Point ToFrame(Point point) => new(View.X + point.X * Scale, View.Y + point.Y * Scale);

    private void DrawOutline(DrawingContext context, Rect outline)
    {
        var bounds = new Rect(ToFrame(outline.TopLeft), ToFrame(outline.BottomRight));
        bounds.Inflate(5 * _unit, 5 * _unit);
        var color = Color.FromRgb(0xF5, 0x9E, 0x0B);
        context.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(70, color.R, color.G, color.B)), 7 * _unit), bounds, 7 * _unit, 7 * _unit);
        context.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(color), 2.5 * _unit), bounds, 7 * _unit, 7 * _unit);
    }

    private void DrawPointer(DrawingContext context, Point tip)
    {
        if (Ripple > 0)
        {
            double radius = (6 + 22 * Ripple) * _unit;
            byte alpha = (byte)(200 * (1 - Ripple));
            context.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(alpha / 3), 0x3B, 0x82, 0xF6)), new Pen(new SolidColorBrush(Color.FromArgb(alpha, 0x3B, 0x82, 0xF6)), 3 * _unit), tip, radius, radius);
        }
        context.PushTransform(new TranslateTransform(tip.X, tip.Y));
        context.PushTransform(new ScaleTransform(1.5 * _unit, 1.5 * _unit));
        context.DrawGeometry(Brushes.Black, new Pen(Brushes.White, 1.4) { LineJoin = PenLineJoin.Round }, Arrow);
        context.Pop();
        context.Pop();
    }

    private void DrawCaption(DrawingContext context)
    {
        var text = Text(Caption, 20, FontWeights.Normal, Brushes.White, _request.Width - 220 * _unit, 2);
        text.TextAlignment = TextAlignment.Center;
        double width = text.Width + 44 * _unit, height = text.Height + 20 * _unit;
        var bounds = new Rect((_request.Width - width) / 2, _request.Height - 14 * _unit - height, width, height);
        context.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(225, 0x12, 0x16, 0x1E)), null, bounds, 10 * _unit, 10 * _unit);
        context.DrawText(text, new Point((_request.Width - text.MaxTextWidth) / 2, bounds.Y + 10 * _unit));
        if (Step.Length == 0) return;
        var step = Text(Step, 13, FontWeights.SemiBold, new SolidColorBrush(_request.Dark ? Color.FromRgb(0x9A, 0xA5, 0xB8) : Color.FromRgb(0x5B, 0x67, 0x7A)), 100 * _unit, 1);
        context.DrawText(step, new Point(24 * _unit, _request.Height - 14 * _unit - step.Height));
    }

    /// <summary>Saves the frame last drawn.</summary>
    public void Save(string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(_frame));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
