using System.Windows;
using System.Windows.Controls;

namespace WpfStudio.App.Features.WindowLayouts;

/// <summary>
/// View › Layout › Apply layout: one item per layout, in the person's order, the first nine numbered. The list is read the
/// first time the submenu opens, so the window does not read it while it starts.
/// </summary>
public sealed class WindowLayoutMenu : MenuItem
{
    public static readonly DependencyProperty LayoutsProperty = DependencyProperty.Register(nameof(Layouts), typeof(WindowLayoutsViewModel), typeof(WindowLayoutMenu), new PropertyMetadata(null, LayoutsChanged));

    public WindowLayoutMenu()
    {
        Header = "Apply layout";
        // An implicit style applies to its exact type only; this item takes the menu's style explicitly.
        SetResourceReference(StyleProperty, typeof(MenuItem));
        SubmenuOpened += (_, _) => Layouts?.EnsureLoaded();
    }

    public WindowLayoutsViewModel? Layouts
    {
        get => (WindowLayoutsViewModel?)GetValue(LayoutsProperty);
        set => SetValue(LayoutsProperty, value);
    }

    private static void LayoutsChanged(DependencyObject target, DependencyPropertyChangedEventArgs args) =>
        ((WindowLayoutMenu)target).ItemsSource = (args.NewValue as WindowLayoutsViewModel)?.Layouts;

    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        base.PrepareContainerForItemOverride(element, item);
        if (element is not MenuItem container || item is not WindowLayoutChoice choice) return;
        container.Header = choice.Header;
        container.Command = Layouts?.ApplyCommand;
        container.CommandParameter = choice.Name;
    }
}
