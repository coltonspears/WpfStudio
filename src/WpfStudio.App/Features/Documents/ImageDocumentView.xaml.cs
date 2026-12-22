using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WpfStudio.App.Features.Documents;

/// <summary>Shows an image at the model's zoom: Ctrl+wheel zooms around the pointer, dragging moves a picture larger than the tab.</summary>
public partial class ImageDocumentView : UserControl
{
    /// <summary>Room around a fitted picture, so its edges can be told from the tab's.</summary>
    private const double Surround = 24;
    /// <summary>From here on a picture's pixels are shown as the squares they are; below, they are blended.</summary>
    private const double PixelZoom = 2;
    private ImageDocumentViewModel? _model;
    private (Point Pointer, double Horizontal, double Vertical)? _drag;

    public ImageDocumentView()
    {
        InitializeComponent();
        DataContextChanged += (_, args) => Attach(args.NewValue as ImageDocumentViewModel);
        Scroller.SizeChanged += (_, _) => Arrange();
        Scroller.PreviewMouseWheel += Wheel;
        Scroller.PreviewMouseLeftButtonDown += StartDrag;
        Scroller.PreviewMouseMove += Drag;
        Scroller.PreviewMouseLeftButtonUp += (_, _) => Scroller.ReleaseMouseCapture();
        Scroller.LostMouseCapture += (_, _) =>
        {
            _drag = null;
            Cursor = null;
        };
    }

    private void Attach(ImageDocumentViewModel? model)
    {
        if (_model is not null) _model.PropertyChanged -= ModelChanged;
        _model = model;
        if (model is not null) model.PropertyChanged += ModelChanged;
        Arrange();
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ImageDocumentViewModel.Image) or nameof(ImageDocumentViewModel.IsFitted)) Arrange();
        // A change of its own keeps the middle of the view in place; the wheel says where the pointer is.
        else if (args.PropertyName == nameof(ImageDocumentViewModel.Zoom)) ZoomAround(_zoomCentre ?? new Point(Scroller.ViewportWidth / 2, Scroller.ViewportHeight / 2));
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Arrange();
    }

    private void Arrange()
    {
        if (_model is not { Image: { } image } model) return;
        // Fitted pictures never scroll. Left to appear by themselves, the bars would take room, change what fits, and go again.
        Scroller.HorizontalScrollBarVisibility = Scroller.VerticalScrollBarVisibility = model.IsFitted ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        var dpi = VisualTreeHelper.GetDpi(this);
        double width = (Scroller.ActualWidth - 2 * Surround) * dpi.DpiScaleX, height = (Scroller.ActualHeight - 2 * Surround) * dpi.DpiScaleY;
        if (model.IsFitted && width > 0 && height > 0) model.FitTo(Math.Min(width / image.PixelWidth, height / image.PixelHeight));
        // One picture pixel is one screen pixel at 100%, whatever the display's scaling and the resolution the file claims.
        Picture.Width = image.PixelWidth * model.Zoom / dpi.DpiScaleX;
        Picture.Height = image.PixelHeight * model.Zoom / dpi.DpiScaleY;
        RenderOptions.SetBitmapScalingMode(Picture, model.Zoom >= PixelZoom ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
    }

    private Point? _zoomCentre;

    private void Wheel(object sender, MouseWheelEventArgs args)
    {
        if (_model is not { HasImage: true } model || !Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
        args.Handled = true;
        _zoomCentre = args.GetPosition(Scroller);
        try
        {
            (args.Delta > 0 ? model.ZoomInCommand : model.ZoomOutCommand).Execute(null);
        }
        finally
        {
            _zoomCentre = null;
        }
    }

    /// <summary>Applies the new zoom so that the part of the picture at <paramref name="centre"/>, a point of the scroller, stays there.</summary>
    private void ZoomAround(Point centre)
    {
        if (Picture.ActualWidth <= 0 || _model is { IsFitted: true })
        {
            Arrange();
            return;
        }
        var before = Scroller.TranslatePoint(centre, Picture);
        double x = before.X / Picture.ActualWidth, y = before.Y / Picture.ActualHeight;
        Arrange();
        Scroller.UpdateLayout();
        var after = Picture.TranslatePoint(new Point(x * Picture.ActualWidth, y * Picture.ActualHeight), Scroller);
        Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset + after.X - centre.X);
        Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + after.Y - centre.Y);
    }

    private void StartDrag(object sender, MouseButtonEventArgs args)
    {
        Scroller.Focus();
        var pointer = args.GetPosition(Scroller);
        // Not on the scroll bars, and not while there is nothing to move.
        if (pointer.X > Scroller.ViewportWidth || pointer.Y > Scroller.ViewportHeight || (Scroller.ScrollableWidth <= 0 && Scroller.ScrollableHeight <= 0)) return;
        if (!Scroller.CaptureMouse()) return;
        _drag = (pointer, Scroller.HorizontalOffset, Scroller.VerticalOffset);
        Cursor = Cursors.SizeAll;
        args.Handled = true;
    }

    private void Drag(object sender, MouseEventArgs args)
    {
        if (_drag is not { } from) return;
        var pointer = args.GetPosition(Scroller);
        Scroller.ScrollToHorizontalOffset(from.Horizontal - (pointer.X - from.Pointer.X));
        Scroller.ScrollToVerticalOffset(from.Vertical - (pointer.Y - from.Pointer.Y));
    }
}
