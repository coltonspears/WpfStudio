using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WpfStudio.App.Features.QuickLook;

/// <summary>
/// The quick look overlay. The view model owns what is shown; this owns what only the screen knows: the size of the
/// visible area for fitting, zooming around the pointer, panning by dragging, the colour under the pointer and the keys.
/// </summary>
public partial class QuickLookOverlay : UserControl
{
    /// <summary>A press that moves less than this is a click, which copies the colour, not a drag.</summary>
    private const double DragThreshold = 3;
    private Point _pressedAt;
    private Point _pressedOffset;
    private bool _pressed, _dragging;

    public QuickLookOverlay()
    {
        InitializeComponent();
        Root.PreviewKeyDown += OnPreviewKeyDown;
        Viewer.SizeChanged += (_, _) => ReportViewport();
        Viewer.PreviewMouseWheel += OnPreviewMouseWheel;
        Viewer.PreviewMouseLeftButtonDown += OnPressed;
        Viewer.PreviewMouseMove += OnMoved;
        Viewer.PreviewMouseLeftButtonUp += OnReleased;
        Viewer.LostMouseCapture += (_, _) =>
        {
            _pressed = false;
            _dragging = false;
        };
        Picture.MouseMove += (_, args) => ShowPixel(args.GetPosition(Picture));
        Picture.MouseLeave += (_, _) => Model?.ClearPointer();
        // The view is built when quick look first opens, after the model already holds a picture.
        Loaded += (_, _) => ReportViewport();
    }

    private QuickLookViewModel? Model => DataContext as QuickLookViewModel;

    /// <summary>The area a fitted picture may fill: the viewer less the margin around the picture.</summary>
    private void ReportViewport() => Model?.SetViewport(Math.Max(0, Viewer.ActualWidth - 2 * Backing.Margin.Left), Math.Max(0, Viewer.ActualHeight - 2 * Backing.Margin.Top));

    private void OnPreviewKeyDown(object sender, KeyEventArgs args)
    {
        if (Model is not { IsPicture: true } model || Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Control)) return;
        var command = args.Key switch
        {
            Key.Left when Keyboard.Modifiers == ModifierKeys.None => model.PreviousCommand,
            Key.Right when Keyboard.Modifiers == ModifierKeys.None => model.NextCommand,
            Key.OemPlus or Key.Add => model.ZoomInCommand,
            Key.OemMinus or Key.Subtract => model.ZoomOutCommand,
            Key.D0 or Key.NumPad0 => model.FitCommand,
            Key.D1 or Key.NumPad1 => model.ActualSizeCommand,
            _ => (ICommand?)null,
        };
        if (command is null) return;
        // The frame list uses Up and Down; Left and Right always move between pictures.
        command.Execute(null);
        args.Handled = true;
    }

    /// <summary>Ctrl+wheel zooms and keeps the pixel under the pointer where it is.</summary>
    private void OnPreviewMouseWheel(object sender, MouseWheelEventArgs args)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control || Model is not { Image: not null } model) return;
        args.Handled = true;
        var pointer = args.GetPosition(Viewer);
        var onPicture = args.GetPosition(Picture);
        var fractionX = Picture.ActualWidth > 0 ? Math.Clamp(onPicture.X / Picture.ActualWidth, 0, 1) : 0.5;
        var fractionY = Picture.ActualHeight > 0 ? Math.Clamp(onPicture.Y / Picture.ActualHeight, 0, 1) : 0.5;
        if (args.Delta > 0) model.ZoomInCommand.Execute(null);
        else model.ZoomOutCommand.Execute(null);
        Viewer.UpdateLayout();
        var moved = Picture.TranslatePoint(new Point(fractionX * Picture.ActualWidth, fractionY * Picture.ActualHeight), Viewer);
        Viewer.ScrollToHorizontalOffset(Viewer.HorizontalOffset + moved.X - pointer.X);
        Viewer.ScrollToVerticalOffset(Viewer.VerticalOffset + moved.Y - pointer.Y);
    }

    private void OnPressed(object sender, MouseButtonEventArgs args)
    {
        // Leave the scroll bars to themselves.
        if (args.OriginalSource is DependencyObject source && FindAncestor<System.Windows.Controls.Primitives.ScrollBar>(source) is not null) return;
        _pressed = true;
        _dragging = false;
        _pressedAt = args.GetPosition(Viewer);
        _pressedOffset = new Point(Viewer.HorizontalOffset, Viewer.VerticalOffset);
        Viewer.CaptureMouse();
        args.Handled = true;
    }

    private void OnMoved(object sender, MouseEventArgs args)
    {
        if (!_pressed) return;
        var position = args.GetPosition(Viewer);
        var delta = position - _pressedAt;
        if (!_dragging && Math.Abs(delta.X) < DragThreshold && Math.Abs(delta.Y) < DragThreshold) return;
        _dragging = true;
        Viewer.ScrollToHorizontalOffset(_pressedOffset.X - delta.X);
        Viewer.ScrollToVerticalOffset(_pressedOffset.Y - delta.Y);
        // While dragging, the pointer reading follows the picture under it.
        ShowPixel(args.GetPosition(Picture));
    }

    private void OnReleased(object sender, MouseButtonEventArgs args)
    {
        if (!_pressed) return;
        var wasClick = !_dragging;
        _pressed = false;
        _dragging = false;
        Viewer.ReleaseMouseCapture();
        if (wasClick && IsOnPicture(args.GetPosition(Picture))) Model?.CopyColorCommand.Execute(null);
        args.Handled = true;
    }

    private bool IsOnPicture(Point point) => point.X >= 0 && point.Y >= 0 && point.X < Picture.ActualWidth && point.Y < Picture.ActualHeight;

    /// <summary>Reads the pixel under the pointer from the shown bitmap, which may be reduced, and reports it in the file's pixels.</summary>
    private void ShowPixel(Point point)
    {
        if (Model is not { SelectedFrame: { } frame } model || !IsOnPicture(point))
        {
            Model?.ClearPointer();
            return;
        }
        var x = Math.Min(frame.PixelWidth - 1, (int)(point.X / Picture.ActualWidth * frame.PixelWidth));
        var y = Math.Min(frame.PixelHeight - 1, (int)(point.Y / Picture.ActualHeight * frame.PixelHeight));
        var bitmap = frame.Image;
        var bitmapX = Math.Min(bitmap.PixelWidth - 1, (int)(point.X / Picture.ActualWidth * bitmap.PixelWidth));
        var bitmapY = Math.Min(bitmap.PixelHeight - 1, (int)(point.Y / Picture.ActualHeight * bitmap.PixelHeight));
        model.PointAt(x, y, ColorAt(bitmap, bitmapX, bitmapY));
    }

    private static Color? ColorAt(BitmapSource bitmap, int x, int y)
    {
        if (x < 0 || y < 0) return null;
        try
        {
            var pixel = new byte[4];
            // Only the one pixel is converted, whatever the picture's size or format.
            new FormatConvertedBitmap(new CroppedBitmap(bitmap, new Int32Rect(x, y, 1, 1)), PixelFormats.Bgra32, null, 0).CopyPixels(pixel, 4, 0);
            return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    private static T? FindAncestor<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element is not null and not T) element = element is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        return element as T;
    }
}
