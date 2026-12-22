using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using WpfStudio.Inspection.DataCapture;
using WpfStudio.Inspection.Protocol;

namespace WpfStudio.Inspection.Agent;

internal sealed partial class RunningInspector
{
    /// <summary>
    /// Reads the selected element's DataContext as a bounded value tree, on the element's dispatcher like every other read
    /// of it. The walk stops itself well inside the dispatcher's two-second limit, so a large or slow view model comes back
    /// cut short rather than timed out; a single getter that hangs still ends in that timeout, as any property read would.
    /// </summary>
    public async Task<LiveDataCaptureResult> CaptureDataAsync(LiveDataCaptureRequest request)
    {
        LiveDataCaptureResult Unavailable(string status) => new(request, false, Status: status);
        if (string.IsNullOrEmpty(request.NodeId) || request.NodeId.Length > 128) return Unavailable("An observed element is required.");
        if (_editingDisposed || request.Revision != _revision || !_entries.TryGetValue(request.NodeId, out var entry) || !entry.Target.TryGetTarget(out var target))
            return Unavailable("The tree has changed or this element is no longer available. Refresh the tree.");
        try
        {
            return await OnDispatcherAsync(target.Dispatcher, token =>
            {
                if (_editingDisposed || request.Revision != _revision || !entry.Source.TryGetTarget(out var source) || source.IsDisposed ||
                    !entry.Root.TryGetTarget(out var root) || source.RootVisual != root || !IsAttached(target, root))
                    return Unavailable("This element has left the presentation tree. Refresh the tree.");
                var (owner, views) = DataContextOwner(target);
                object? data = target is FrameworkElement element ? element.DataContext : target is FrameworkContentElement content ? content.DataContext : null;
                var walker = new LiveDataGraphWalker(new LiveDataWalkerOptions
                {
                    MaximumDepth = Math.Clamp(request.MaximumDepth, 1, 8),
                    MaximumItems = Math.Clamp(request.MaximumItems, 1, 200),
                    FormatValue = FormatCapturedValue,
                    SkipType = CapturedSkipReason
                });
                var value = walker.Walk(data, token);
                return new LiveDataCaptureResult(request, true, value, null, walker.Truncated, owner is null ? null : TypeName(owner.GetType()), views, walker.Redacted.ToArray());
            }).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return Unavailable("The data could not be captured: " + Limit(exception.GetBaseException().Message, 1500));
        }
    }

    /// <summary>
    /// The element the DataContext is set on, found by walking up while the value is inherited, and the application's own
    /// element types passed on the way, innermost first: one of them is the view whose XAML should declare the data.
    /// </summary>
    private static (DependencyObject? Owner, IReadOnlyList<string> Views) DataContextOwner(DependencyObject target)
    {
        var views = new List<string>();
        var visited = new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance);
        for (DependencyObject? current = target; current is not null && visited.Count < 512 && visited.Add(current);
            current = current is Visual or Visual3D ? LogicalTreeHelper.GetParent(current) ?? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
        {
            // Only framework elements take part in DataContext inheritance.
            if (current is not (FrameworkElement or FrameworkContentElement)) continue;
            if (!LiveDataGraphWalker.IsFramework(current.GetType().Assembly) && views.Count < 16) views.Add(TypeName(current.GetType()));
            if (DependencyPropertyHelper.GetValueSource(current, FrameworkElement.DataContextProperty).BaseValueSource != BaseValueSource.Inherited) return (current, views);
        }
        return (null, views);
    }

    /// <summary>WPF values that a XAML attribute takes as text, written as their own converters read them.</summary>
    private static string? FormatCapturedValue(object value) => value switch
    {
        Color color => color.ToString(CultureInfo.InvariantCulture),
        SolidColorBrush brush => brush.Color.ToString(CultureInfo.InvariantCulture),
        Thickness or CornerRadius or GridLength or Point or Size or Rect => Format(value),
        FontFamily family => family.Source,
        FontWeight or FontStyle or FontStretch => Convert.ToString(value, CultureInfo.InvariantCulture),
        _ => null
    };

    /// <summary>UI objects and the dispatcher are the view, not its data. A brush or other freezable is read only when it is a value written as text.</summary>
    private static string? CapturedSkipReason(Type type) =>
        typeof(DispatcherObject).IsAssignableFrom(type) && !typeof(Freezable).IsAssignableFrom(type) || type == typeof(Dispatcher)
            ? "Not read: UI elements and other dispatcher objects are part of the view, not its data." : null;
}
