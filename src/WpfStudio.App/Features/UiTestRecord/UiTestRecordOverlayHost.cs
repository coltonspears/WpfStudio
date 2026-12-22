using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace WpfStudio.App.Features.UiTestRecord;

/// <summary>
/// Puts the Record UI test overlay over the window the first time it opens, as the window's other overlays are placed: across the whole of
/// its root grid, above the panes. Set on the Build › Record UI test… menu item, whose model stays null until the command first runs, so the
/// window builds nothing for it at startup.
/// </summary>
public static class UiTestRecordOverlayHost
{
    public static readonly DependencyProperty ModelProperty = DependencyProperty.RegisterAttached("Model", typeof(UiTestRecordViewModel), typeof(UiTestRecordOverlayHost),
        new PropertyMetadata(null, ModelChanged));

    public static UiTestRecordViewModel? GetModel(DependencyObject element) => (UiTestRecordViewModel?)element.GetValue(ModelProperty);
    public static void SetModel(DependencyObject element, UiTestRecordViewModel? value) => element.SetValue(ModelProperty, value);

    /// <summary>What each menu item watches, and the overlay it put up.</summary>
    private sealed class UiTestRecordAttachment
    {
        public PropertyChangedEventHandler? Handler;
        public FrameworkElement? Host;
    }

    private static readonly ConditionalWeakTable<FrameworkElement, UiTestRecordAttachment> Attachments = [];

    private static void ModelChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not FrameworkElement owner) return;
        var attachment = Attachments.GetOrCreateValue(owner);
        if (e.OldValue is UiTestRecordViewModel old && attachment.Handler is { } previous) old.PropertyChanged -= previous;
        attachment.Handler = null;
        if (e.NewValue is not UiTestRecordViewModel model) return;
        attachment.Handler = (sender, args) =>
        {
            if (args.PropertyName == nameof(UiTestRecordViewModel.IsOpen) && sender is UiTestRecordViewModel { IsOpen: true } opened) Show(owner, attachment, opened);
        };
        model.PropertyChanged += attachment.Handler;
        // The model is made by the command that opens it, so it may be open before this binding sees it.
        if (model.IsOpen) Show(owner, attachment, model);
    }

    private static void Show(FrameworkElement owner, UiTestRecordAttachment attachment, UiTestRecordViewModel model)
    {
        if (attachment.Host is { } shown && ReferenceEquals(shown.DataContext, model) && shown.Parent is not null) return;
        if (WindowOf(owner)?.Content is not Panel root) return;
        if (attachment.Host is { Parent: Panel parent } stale) parent.Children.Remove(stale);
        var host = new ContentControl { Focusable = false, IsTabStop = false, DataContext = model, Content = new UiTestRecordOverlay() };
        if (root is Grid grid) Grid.SetRowSpan(host, Math.Max(1, grid.RowDefinitions.Count));
        Panel.SetZIndex(host, 38);
        host.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(UiTestRecordViewModel.IsOpen)) { Converter = new BooleanToVisibilityConverter() });
        root.Children.Add(host);
        attachment.Host = host;
    }

    /// <summary>The menu item's window; one opened from the command palette may never have been shown, so its menus are followed up as well.</summary>
    private static Window? WindowOf(DependencyObject owner)
    {
        if (Window.GetWindow(owner) is { } window) return window;
        for (var element = LogicalTreeHelper.GetParent(owner); element is not null; element = LogicalTreeHelper.GetParent(element))
            if (element is Window parent) return parent;
        return null;
    }
}
