using System.Collections.Specialized;
using System.Windows;
using System.Windows.Threading;
using AvalonDock;
using AvalonDock.Layout;
using WpfStudio.App.Features.Documents;

namespace WpfStudio.App.Behaviors;

/// <summary>
/// Puts pinned tabs before the others in each tab group. The shell keeps its document list in that order, but the dock does not
/// follow a move within the list it shows, so the tabs are moved here whenever the list reorders or grows.
/// </summary>
public static class PinnedTabs
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.RegisterAttached("Source", typeof(INotifyCollectionChanged), typeof(PinnedTabs), new PropertyMetadata(null, SourceChanged));
    private static readonly DependencyProperty HandlerProperty = DependencyProperty.RegisterAttached("Handler", typeof(NotifyCollectionChangedEventHandler), typeof(PinnedTabs));
    public static void SetSource(DependencyObject target, INotifyCollectionChanged? value) => target.SetValue(SourceProperty, value);
    public static INotifyCollectionChanged? GetSource(DependencyObject target) => (INotifyCollectionChanged?)target.GetValue(SourceProperty);

    private static void SourceChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not DockingManager manager) return;
        if (args.OldValue is INotifyCollectionChanged previous && manager.GetValue(HandlerProperty) is NotifyCollectionChangedEventHandler old) previous.CollectionChanged -= old;
        if (args.NewValue is not INotifyCollectionChanged source)
        {
            manager.ClearValue(HandlerProperty);
            return;
        }
        NotifyCollectionChangedEventHandler handler = (_, change) =>
        {
            // After the dock has added the tabs of this change: a restored layout or a new tab can put one before a pinned tab.
            if (change.Action is NotifyCollectionChangedAction.Move or NotifyCollectionChangedAction.Add) _ = manager.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Reorder(manager));
        };
        manager.SetValue(HandlerProperty, handler);
        source.CollectionChanged += handler;
    }

    private static void Reorder(DockingManager manager)
    {
        if (manager.Layout is null) return;
        foreach (var pane in manager.Layout.Descendents().OfType<LayoutDocumentPane>().ToArray())
        {
            var shown = pane.Children.ToList();
            var ordered = shown.Where(IsPinned).Concat(shown.Where(tab => !IsPinned(tab))).ToList();
            for (int i = 0; i < ordered.Count; i++)
            {
                int from = pane.Children.IndexOf(ordered[i]);
                if (from != i) pane.MoveChild(from, i);
            }
        }
    }

    private static bool IsPinned(LayoutContent tab) => tab.Content is IDocumentTab { IsPinned: true };
}
