using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace WpfStudio.App.Features.LaunchSets;

/// <summary>
/// Puts the launch set editor over the window the first time it opens, as the window's other overlays are placed: across the
/// whole of its root grid, above the panes. Set on the startup project dropdown, which opens it. Nothing is built until then,
/// so the window does not pay for it at startup.
/// </summary>
public static class LaunchSetOverlayHost
{
    public static readonly DependencyProperty ModelProperty = DependencyProperty.RegisterAttached("Model", typeof(LaunchSetsViewModel), typeof(LaunchSetOverlayHost),
        new PropertyMetadata(null, ModelChanged));

    public static LaunchSetsViewModel? GetModel(DependencyObject element) => (LaunchSetsViewModel?)element.GetValue(ModelProperty);
    public static void SetModel(DependencyObject element, LaunchSetsViewModel? value) => element.SetValue(ModelProperty, value);

    /// <summary>What each dropdown watches, and the overlay it put up.</summary>
    private sealed class Attachment
    {
        public PropertyChangedEventHandler? Handler;
        public FrameworkElement? Host;
    }

    private static readonly ConditionalWeakTable<FrameworkElement, Attachment> Attachments = [];

    private static void ModelChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not FrameworkElement owner) return;
        var attachment = Attachments.GetOrCreateValue(owner);
        if (e.OldValue is LaunchSetsViewModel old && attachment.Handler is { } previous) old.PropertyChanged -= previous;
        attachment.Handler = null;
        if (e.NewValue is not LaunchSetsViewModel model) return;
        attachment.Handler = (sender, args) =>
        {
            if (args.PropertyName == nameof(LaunchSetsViewModel.IsOpen) && sender is LaunchSetsViewModel { IsOpen: true } opened) Show(owner, attachment, opened);
        };
        model.PropertyChanged += attachment.Handler;
    }

    private static void Show(FrameworkElement owner, Attachment attachment, LaunchSetsViewModel model)
    {
        if (attachment.Host is { } shown && ReferenceEquals(shown.DataContext, model)) return;
        if (Window.GetWindow(owner)?.Content is not Panel root) return;
        if (attachment.Host is { Parent: Panel parent } stale) parent.Children.Remove(stale);
        var host = new ContentControl { Focusable = false, IsTabStop = false, DataContext = model, Content = new LaunchSetsOverlay() };
        if (root is Grid grid) Grid.SetRowSpan(host, Math.Max(1, grid.RowDefinitions.Count));
        Panel.SetZIndex(host, 35);
        host.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(LaunchSetsViewModel.IsOpen)) { Converter = new BooleanToVisibilityConverter() });
        root.Children.Add(host);
        attachment.Host = host;
    }
}
