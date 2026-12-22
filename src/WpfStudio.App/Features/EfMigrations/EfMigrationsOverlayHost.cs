using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;

namespace WpfStudio.App.Features.EfMigrations;

/// <summary>
/// Puts the EF Core migrations window over the main window the first time it opens, where the window's other overlays are:
/// across the whole of its root grid, above the panes. Set on the Tools menu item that opens it. Nothing is built until then,
/// so the window pays nothing for it at startup, and its list is created only when it is first shown.
/// </summary>
public static class EfMigrationsOverlayHost
{
    public static readonly DependencyProperty ModelProperty = DependencyProperty.RegisterAttached("Model", typeof(EfMigrationsViewModel), typeof(EfMigrationsOverlayHost),
        new PropertyMetadata(null, ModelChanged));

    public static EfMigrationsViewModel? GetModel(DependencyObject element) => (EfMigrationsViewModel?)element.GetValue(ModelProperty);
    public static void SetModel(DependencyObject element, EfMigrationsViewModel? value) => element.SetValue(ModelProperty, value);

    /// <summary>What each element watches, and the overlay it put up.</summary>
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
        if (e.OldValue is EfMigrationsViewModel old && attachment.Handler is { } previous) old.PropertyChanged -= previous;
        attachment.Handler = null;
        if (e.NewValue is not EfMigrationsViewModel model) return;
        attachment.Handler = (sender, args) =>
        {
            if (args.PropertyName == nameof(EfMigrationsViewModel.IsOpen) && sender is EfMigrationsViewModel { IsOpen: true } opened) Show(owner, attachment, opened);
        };
        model.PropertyChanged += attachment.Handler;
        if (model.IsOpen) Show(owner, attachment, model);
    }

    private static void Show(FrameworkElement owner, Attachment attachment, EfMigrationsViewModel model)
    {
        if (attachment.Host is { Parent: not null } shown && ReferenceEquals(shown.DataContext, model)) return;
        // A menu item that was never opened can be outside the window's visual tree, so fall back to the shown main window.
        var window = Window.GetWindow(owner) ?? Application.Current?.Windows.OfType<MainWindow>().FirstOrDefault(main => new WindowInteropHelper(main).Handle != 0);
        if (window?.Content is not Panel root) return;
        if (attachment.Host is { Parent: Panel parent } stale) parent.Children.Remove(stale);
        var host = new ContentControl { Focusable = false, IsTabStop = false, DataContext = model, Content = new EfMigrationsView() };
        if (root is Grid grid) Grid.SetRowSpan(host, Math.Max(1, grid.RowDefinitions.Count));
        Panel.SetZIndex(host, 38);
        host.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(EfMigrationsViewModel.IsOpen)) { Converter = new BooleanToVisibilityConverter() });
        root.Children.Add(host);
        attachment.Host = host;
    }
}
