using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace WpfStudio.App.Features.GridEditor;

/// <summary>
/// Puts the grid editor over the window the first time it opens, as the window's other overlays are placed: across the whole of its root grid,
/// above the panes. Set on the menu item that opens it; the palette and Ctrl+. open the same view model, so the overlay appears for them too.
/// Nothing of the form is built until then, so the window does not pay for it at startup.
/// </summary>
public static class GridEditorOverlayHost
{
    public static readonly DependencyProperty ModelProperty = DependencyProperty.RegisterAttached("Model", typeof(GridEditorViewModel), typeof(GridEditorOverlayHost),
        new PropertyMetadata(null, ModelChanged));

    public static GridEditorViewModel? GetModel(DependencyObject element) => (GridEditorViewModel?)element.GetValue(ModelProperty);
    public static void SetModel(DependencyObject element, GridEditorViewModel? value) => element.SetValue(ModelProperty, value);

    /// <summary>What each owner watches, and the overlay it put up.</summary>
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
        if (e.OldValue is GridEditorViewModel old && attachment.Handler is { } previous) old.PropertyChanged -= previous;
        attachment.Handler = null;
        if (e.NewValue is not GridEditorViewModel model) return;
        attachment.Handler = (sender, args) =>
        {
            if (args.PropertyName == nameof(GridEditorViewModel.IsOpen) && sender is GridEditorViewModel { IsOpen: true } opened) Show(owner, attachment, opened);
        };
        model.PropertyChanged += attachment.Handler;
        if (model.IsOpen) Show(owner, attachment, model);
    }

    private static void Show(FrameworkElement owner, Attachment attachment, GridEditorViewModel model)
    {
        if (attachment.Host is { } shown && ReferenceEquals(shown.DataContext, model)) return;
        if (WindowOf(owner)?.Content is not Panel root) return;
        if (attachment.Host is { Parent: Panel parent } stale) parent.Children.Remove(stale);
        var host = new ContentControl { Focusable = false, IsTabStop = false, DataContext = model, Content = new GridEditorView() };
        if (root is Grid grid) Grid.SetRowSpan(host, Math.Max(1, grid.RowDefinitions.Count));
        Panel.SetZIndex(host, 35);
        host.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(GridEditorViewModel.IsOpen)) { Converter = new BooleanToVisibilityConverter() });
        root.Children.Add(host);
        attachment.Host = host;
    }

    /// <summary>The owner's window. A menu item in a submenu that was never opened is not in the window's visual tree yet, so its logical parents are walked too.</summary>
    private static Window? WindowOf(FrameworkElement owner)
    {
        if (Window.GetWindow(owner) is { } window) return window;
        for (DependencyObject? at = owner; at is not null; at = LogicalTreeHelper.GetParent(at))
            if (at is Window found) return found;
        return null;
    }
}
