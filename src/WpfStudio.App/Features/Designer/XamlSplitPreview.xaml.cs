using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace WpfStudio.App.Features.Designer;

/// <summary>
/// View-only side of a split XAML tab: reports whether it is on screen, gives the designer's canvas its viewport size
/// while it is the one previewed, and zooms with Ctrl+wheel and pans with the middle button as the designer does.
/// </summary>
public partial class XamlSplitPreview : UserControl
{
    private XamlSplitViewModel? _split;
    private Point? _panOrigin;
    private Vector _panStart;
    private bool _shownQueued;

    public XamlSplitPreview()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as XamlSplitViewModel);
        Loaded += (_, _) => { Attach(DataContext as XamlSplitViewModel); QueueShown(); };
        Unloaded += (_, _) => { _split?.SetShown(this, false); Attach(null); };
        IsVisibleChanged += (_, _) => { if (!IsVisible) _split?.SetShown(this, false); else QueueShown(); };
        CanvasScroller.SizeChanged += (_, _) => PushViewport();
        CanvasScroller.PreviewMouseWheel += CanvasWheel;
        CanvasScroller.PreviewMouseDown += PanStart;
        CanvasScroller.PreviewMouseMove += PanMove;
        CanvasScroller.PreviewMouseUp += PanEnd;
        CanvasScroller.LostMouseCapture += (_, _) => EndPan();
    }

    private DesignerViewModel? Designer => _split?.LiveDesigner;

    private void Attach(XamlSplitViewModel? split)
    {
        if (ReferenceEquals(split, _split)) return;
        if (_split is { } previous) { previous.PropertyChanged -= SplitChanged; previous.SetShown(this, false); }
        _split = split;
        if (split is null) return;
        split.PropertyChanged += SplitChanged;
        QueueShown();
    }

    // The preview starts once the tab has been drawn, so opening a split file never holds back its text.
    private void QueueShown()
    {
        if (_shownQueued || _split is null) return;
        _shownQueued = true;
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _shownQueued = false;
            _split?.SetShown(this, IsLoaded && IsVisible);
        }));
    }

    private void SplitChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(XamlSplitViewModel.LiveDesigner)) PushViewport();
    }

    private void PushViewport()
    {
        if (Designer is not { } designer || !CanvasScroller.IsLoaded || CanvasScroller.ActualWidth <= 0) return;
        designer.Canvas.PixelsPerUnit = VisualTreeHelper.GetDpi(this).DpiScaleX;
        designer.Canvas.ViewportWidth = CanvasScroller.ActualWidth;
        designer.Canvas.ViewportHeight = CanvasScroller.ActualHeight;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        PushViewport();
    }

    private void ShowSplitMenu(object sender, RoutedEventArgs args)
    {
        if (SplitMenuButton.ContextMenu is not { } menu) return;
        menu.DataContext = DataContext;
        menu.PlacementTarget = SplitMenuButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void CanvasWheel(object sender, MouseWheelEventArgs args)
    {
        if (Designer is not { } designer || Keyboard.Modifiers != ModifierKeys.Control || args.Delta == 0) return;
        args.Handled = true;
        double previous = designer.Canvas.Zoom, next = PreviewCanvasViewModel.StepZoom(previous, args.Delta > 0 ? 1 : -1);
        if (Math.Abs(next - previous) < 0.0001) return;
        // Keep the artboard point under the pointer in place.
        var pointer = args.GetPosition(CanvasScroller);
        double x = CanvasScroller.HorizontalOffset + pointer.X, y = CanvasScroller.VerticalOffset + pointer.Y;
        designer.Canvas.Zoom = next;
        CanvasScroller.UpdateLayout();
        CanvasScroller.ScrollToHorizontalOffset(Math.Max(0, x * next / previous - pointer.X));
        CanvasScroller.ScrollToVerticalOffset(Math.Max(0, y * next / previous - pointer.Y));
    }

    private void PanStart(object sender, MouseButtonEventArgs args)
    {
        if (args.ChangedButton != MouseButton.Middle) return;
        _panOrigin = args.GetPosition(CanvasScroller);
        _panStart = new Vector(CanvasScroller.HorizontalOffset, CanvasScroller.VerticalOffset);
        if (!CanvasScroller.CaptureMouse()) { _panOrigin = null; return; }
        CanvasScroller.Cursor = Cursors.ScrollAll;
        args.Handled = true;
    }

    private void PanMove(object sender, MouseEventArgs args)
    {
        if (_panOrigin is not { } origin) return;
        var delta = args.GetPosition(CanvasScroller) - origin;
        CanvasScroller.ScrollToHorizontalOffset(Math.Max(0, _panStart.X - delta.X));
        CanvasScroller.ScrollToVerticalOffset(Math.Max(0, _panStart.Y - delta.Y));
        args.Handled = true;
    }

    private void PanEnd(object sender, MouseButtonEventArgs args)
    {
        if (args.ChangedButton != MouseButton.Middle || _panOrigin is null) return;
        args.Handled = true;
        CanvasScroller.ReleaseMouseCapture();
        EndPan();
    }

    private void EndPan()
    {
        _panOrigin = null;
        CanvasScroller.ClearValue(CursorProperty);
    }
}
