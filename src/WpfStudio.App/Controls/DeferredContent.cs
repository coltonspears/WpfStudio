using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace WpfStudio.App.Controls;

/// <summary>
/// Shows a template that is built the first time it is needed, and laid out once its bindings have attached.
/// <para>
/// A collapsed control is never measured, so an overlay or a pane that is not opened costs nothing. When it is opened, WPF
/// builds the template during the layout pass and lays it out at once, but bindings made in that pass attach only after it.
/// Everything a binding hides is therefore laid out too: opening About laid out every release note ever written, and held
/// the window for seven seconds. This control builds in one pass, lets the bindings attach and lays out in the next.
/// </para>
/// </summary>
public class DeferredContent : ContentControl
{
    private bool _built;
    private bool _bound;

    static DeferredContent()
    {
        FocusableProperty.OverrideMetadata(typeof(DeferredContent), new FrameworkPropertyMetadata(false));
        KeyboardNavigation.IsTabStopProperty.OverrideMetadata(typeof(DeferredContent), new FrameworkPropertyMetadata(false));
    }

    protected override Size MeasureOverride(Size constraint)
    {
        if (_bound) return base.MeasureOverride(constraint);
        if (!_built)
        {
            _built = true;
            Build(this);
            // WPF queued the attaching at this priority while the template was built, so it runs before this does.
            _ = Dispatcher.BeginInvoke(DispatcherPriority.DataBind, ShowBound);
        }
        return default;
    }

    // Arranging a child that was never measured would measure it.
    protected override Size ArrangeOverride(Size arrangeBounds) => _bound ? base.ArrangeOverride(arrangeBounds) : arrangeBounds;

    private void ShowBound()
    {
        _bound = true;
        InvalidateMeasure();
        InvalidateArrange();
    }

    // Down to the content's own elements: this control's template holds a presenter, and the presenter's is the content.
    private static void Build(FrameworkElement element)
    {
        element.ApplyTemplate();
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
        {
            if (VisualTreeHelper.GetChild(element, index) is ContentPresenter presenter) presenter.ApplyTemplate();
            else if (VisualTreeHelper.GetChild(element, index) is Border { Child: ContentPresenter nested }) nested.ApplyTemplate();
        }
    }
}
