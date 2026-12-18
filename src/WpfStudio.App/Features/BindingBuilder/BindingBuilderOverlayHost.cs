using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace WpfStudio.App.Features.BindingBuilder;

/// <summary>
/// Puts the binding builder over the main window the first time it opens, where the window's own overlays sit: across all its rows, above
/// the panes, shown while the form is open. It is added then rather than written into the window's markup, so nothing of it exists until
/// Edit binding is used.
/// </summary>
public static class BindingBuilderOverlayHost
{
    public static void Show(BindingBuilderViewModel form)
    {
        // Only the application's own thread may read its windows; the shell opens the form there, a test or a worker may not.
        if (Application.Current is not { } app || !app.CheckAccess()) return;
        if (app.Windows.OfType<MainWindow>().FirstOrDefault() is not { } window) return;
        var root = window.Root;
        if (root.Children.OfType<ContentControl>().Any(child => child.Content is BindingBuilderView)) return;
        var host = new ContentControl { Focusable = false, IsTabStop = false, DataContext = form, Content = new BindingBuilderView() };
        Grid.SetRowSpan(host, Math.Max(1, root.RowDefinitions.Count));
        Panel.SetZIndex(host, 35);
        host.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(BindingBuilderViewModel.IsOpen)) { Mode = BindingMode.OneWay, Converter = new BooleanToVisibilityConverter() });
        root.Children.Add(host);
    }
}
