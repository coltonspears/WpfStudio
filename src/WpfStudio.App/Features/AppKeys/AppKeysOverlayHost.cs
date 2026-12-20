using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace WpfStudio.App.Features.AppKeys;

/// <summary>
/// Puts the keyboard map over the window the first time it opens, as the window's other overlays are placed: across the whole
/// of its root grid, above the panes. Set on the menu item that opens it. Nothing is built until then, so the window does not
/// pay for it at startup.
/// </summary>
public static class AppKeysOverlayHost
{
    public static readonly DependencyProperty ModelProperty = DependencyProperty.RegisterAttached("Model", typeof(AppKeysViewModel), typeof(AppKeysOverlayHost),
        new PropertyMetadata(null, ModelChanged));

    public static AppKeysViewModel? GetModel(DependencyObject element) => (AppKeysViewModel?)element.GetValue(ModelProperty);
    public static void SetModel(DependencyObject element, AppKeysViewModel? value) => element.SetValue(ModelProperty, value);

    /// <summary>What each menu item watches, and the overlay it put up.</summary>
    private sealed class AppKeysAttachment
    {
        public PropertyChangedEventHandler? Handler;
        public FrameworkElement? Host;
    }

    private static readonly ConditionalWeakTable<FrameworkElement, AppKeysAttachment> Attachments = [];

    private static void ModelChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not FrameworkElement owner) return;
        var attachment = Attachments.GetOrCreateValue(owner);
        if (e.OldValue is AppKeysViewModel old && attachment.Handler is { } previous) old.PropertyChanged -= previous;
        attachment.Handler = null;
        if (e.NewValue is not AppKeysViewModel model) return;
        attachment.Handler = (sender, args) =>
        {
            if (args.PropertyName == nameof(AppKeysViewModel.IsOpen) && sender is AppKeysViewModel { IsOpen: true } opened) Show(owner, attachment, opened);
        };
        model.PropertyChanged += attachment.Handler;
    }

    private static void Show(FrameworkElement owner, AppKeysAttachment attachment, AppKeysViewModel model)
    {
        if (attachment.Host is { } shown && ReferenceEquals(shown.DataContext, model)) return;
        if (WindowOf(owner)?.Content is not Panel root) return;
        if (attachment.Host is { Parent: Panel parent } stale) parent.Children.Remove(stale);
        var host = new ContentControl { Focusable = false, IsTabStop = false, DataContext = model, Content = new AppKeysOverlay() };
        if (root is Grid grid) Grid.SetRowSpan(host, Math.Max(1, grid.RowDefinitions.Count));
        Panel.SetZIndex(host, 38);
        host.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(AppKeysViewModel.IsOpen)) { Converter = new BooleanToVisibilityConverter() });
        root.Children.Add(host);
        attachment.Host = host;
    }

    /// <summary>The window of a menu item, which a closed submenu holds only in its logical tree.</summary>
    private static Window? WindowOf(DependencyObject owner)
    {
        if (Window.GetWindow(owner) is { } window) return window;
        for (var current = LogicalTreeHelper.GetParent(owner); current is not null; current = LogicalTreeHelper.GetParent(current))
            if (current is Window found) return found;
        return null;
    }
}
