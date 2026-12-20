using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace WpfStudio.App.Features.ApiContract;

/// <summary>
/// Puts the API contract overlay over the window when it first opens, the way the window's own overlays sit: across the
/// whole of its root grid, above the panes. Set on the Tools › Check API against OpenAPI… menu item. The model stays null
/// until that command first runs, so nothing is built for the overlay when the window starts.
/// </summary>
public static class ApiContractOverlayHost
{
    public static readonly DependencyProperty ModelProperty = DependencyProperty.RegisterAttached("Model", typeof(ApiContractViewModel), typeof(ApiContractOverlayHost),
        new PropertyMetadata(null, OnModelChanged));

    public static ApiContractViewModel? GetModel(DependencyObject element) => (ApiContractViewModel?)element.GetValue(ModelProperty);
    public static void SetModel(DependencyObject element, ApiContractViewModel? value) => element.SetValue(ModelProperty, value);

    /// <summary>The model a menu item listens to, and the overlay it placed.</summary>
    private sealed class ApiContractOverlayPlacement
    {
        public PropertyChangedEventHandler? Listener;
        public FrameworkElement? Overlay;
    }

    private static readonly ConditionalWeakTable<FrameworkElement, ApiContractOverlayPlacement> Placements = [];

    private static void OnModelChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not FrameworkElement owner) return;
        var placement = Placements.GetOrCreateValue(owner);
        if (e.OldValue is ApiContractViewModel old && placement.Listener is { } listener) old.PropertyChanged -= listener;
        placement.Listener = null;
        if (e.NewValue is not ApiContractViewModel model) return;
        placement.Listener = (sender, args) =>
        {
            if (args.PropertyName == nameof(ApiContractViewModel.IsOpen) && sender is ApiContractViewModel { IsOpen: true } opened) Place(owner, placement, opened);
        };
        model.PropertyChanged += placement.Listener;
        // The command creates the model and opens it at once, so it can be open before this binding sees it.
        if (model.IsOpen) Place(owner, placement, model);
    }

    private static void Place(FrameworkElement owner, ApiContractOverlayPlacement placement, ApiContractViewModel model)
    {
        if (placement.Overlay is { Parent: not null } placed && ReferenceEquals(placed.DataContext, model)) return;
        if (WindowOf(owner)?.Content is not Panel root) return;
        if (placement.Overlay is { Parent: Panel parent } stale) parent.Children.Remove(stale);
        var overlay = new ContentControl { Focusable = false, IsTabStop = false, DataContext = model, Content = new ApiContractOverlay() };
        if (root is Grid grid) Grid.SetRowSpan(overlay, Math.Max(1, grid.RowDefinitions.Count));
        Panel.SetZIndex(overlay, 38);
        overlay.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(ApiContractViewModel.IsOpen)) { Converter = new BooleanToVisibilityConverter() });
        root.Children.Add(overlay);
        placement.Overlay = overlay;
    }

    /// <summary>The menu item's window. A menu item reached from the command palette may never have been shown, so its menus are walked up as well.</summary>
    private static Window? WindowOf(DependencyObject owner)
    {
        if (Window.GetWindow(owner) is { } window) return window;
        for (var element = LogicalTreeHelper.GetParent(owner); element is not null; element = LogicalTreeHelper.GetParent(element))
            if (element is Window found) return found;
        return null;
    }
}
