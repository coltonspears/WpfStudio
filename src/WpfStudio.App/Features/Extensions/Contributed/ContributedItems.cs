using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using WpfStudio.App.Controls;
using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.App.Features.Extensions.Contributed;

/// <summary>
/// Adds the items of extensions to the end of a menu each time it opens.
/// </summary>
public static class ContributedItems
{
    /// <summary>
    /// The commands to take items from. Set on the window.
    /// </summary>
    public static readonly DependencyProperty SourceProperty =
        DependencyProperty.RegisterAttached("Source", typeof(ContributedCommandsViewModel), typeof(ContributedItems), new PropertyMetadata(null));

    /// <summary>
    /// The place whose items a menu shows: one of <see cref="MenuPlaces"/>, or the id of an extension's own menu.
    /// </summary>
    public static readonly DependencyProperty PlaceProperty =
        DependencyProperty.RegisterAttached("Place", typeof(string), typeof(ContributedItems), new PropertyMetadata(null, OnPlaceChanged));

    private static readonly DependencyProperty IsAddedProperty =
        DependencyProperty.RegisterAttached("IsAdded", typeof(bool), typeof(ContributedItems), new PropertyMetadata(false));

    /// <summary>
    /// Gets where a window's menus take added items from.
    /// </summary>
    public static ContributedCommandsViewModel? GetSource(DependencyObject element) => (ContributedCommandsViewModel?)element.GetValue(SourceProperty);

    /// <summary>
    /// Sets where a window's menus take added items from.
    /// </summary>
    public static void SetSource(DependencyObject element, ContributedCommandsViewModel? value) => element.SetValue(SourceProperty, value);

    /// <summary>
    /// Gets the place whose items a menu shows.
    /// </summary>
    public static string? GetPlace(DependencyObject element) => (string?)element.GetValue(PlaceProperty);

    /// <summary>
    /// Sets the place whose items a menu shows.
    /// </summary>
    public static void SetPlace(DependencyObject element, string? value) => element.SetValue(PlaceProperty, value);

    /// <summary>
    /// Puts the items of a place into a menu, in place of those added before.
    /// </summary>
    public static void Fill(ItemsControl menu, ContributedCommandsViewModel source)
    {
        List<Control> earlier = [.. menu.Items.OfType<Control>().Where(item => (bool)item.GetValue(IsAddedProperty))];
        foreach (var item in earlier)
        {
            menu.Items.Remove(item);
        }

        if (GetPlace(menu) is not { } place || source.MenuAt(place) is not { Count: > 0 } nodes)
        {
            return;
        }

        if (menu.Items.Count > 0)
        {
            Add(menu, new Separator());
        }

        foreach (var node in nodes)
        {
            Add(menu, ItemOf(node, source));
        }
    }

    private static void OnPlaceChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is MenuItem item)
        {
            item.SubmenuOpened -= OnSubmenuOpened;
            item.SubmenuOpened += OnSubmenuOpened;
        }
        else if (element is ContextMenu menu)
        {
            menu.Opened -= OnContextMenuOpened;
            menu.Opened += OnContextMenuOpened;
        }
    }

    private static void OnSubmenuOpened(object sender, RoutedEventArgs args)
    {
        // A menu inside this one raises the same event.
        if (ReferenceEquals(sender, args.OriginalSource) && Window.GetWindow((DependencyObject)sender) is { } window && GetSource(window) is { } source)
        {
            Fill((ItemsControl)sender, source);
        }
    }

    private static void OnContextMenuOpened(object sender, RoutedEventArgs args)
    {
        var menu = (ContextMenu)sender;
        if (menu.PlacementTarget is { } target && Window.GetWindow(target) is { } window && GetSource(window) is { } source)
        {
            Fill(menu, source);
        }
    }

    private static void Add(ItemsControl menu, Control item)
    {
        item.SetValue(IsAddedProperty, true);
        menu.Items.Add(item);
    }

    private static Control ItemOf(MenuNode node, ContributedCommandsViewModel source) => node switch
    {
        CommandNode command => ItemOf(command.Command, source),
        SubmenuNode submenu => ItemOf(submenu, source),
        _                   => new Separator()
    };

    private static MenuItem ItemOf(SubmenuNode submenu, ContributedCommandsViewModel source)
    {
        var item = new MenuItem { Header = new TextBlock { Text = submenu.Menu.Title } };
        foreach (var node in submenu.Items)
        {
            item.Items.Add(ItemOf(node, source));
        }

        return item;
    }

    private static MenuItem ItemOf(ContributedCommand command, ContributedCommandsViewModel source)
    {
        // As a text block, so that an underscore in the title shows instead of marking an access key.
        var title = new TextBlock();
        title.SetBinding(TextBlock.TextProperty, new Binding(nameof(ContributedCommand.Title)) { Source = command });
        var item = new MenuItem
        {
            Header = title,
            Command = source.RunItemCommand,
            CommandParameter = command,
            InputGestureText = source.ShortcutOf(command),
            ToolTip = command.Detail.Length > 0 ? command.Detail : null
        };
        item.SetBinding(UIElement.IsEnabledProperty, new Binding(nameof(ContributedCommand.IsEnabled)) { Source = command });
        item.SetBinding(MenuItem.IsCheckedProperty, new Binding(nameof(ContributedCommand.IsChecked)) { Source = command, Mode = BindingMode.OneWay });

        if (command.Icon is { Glyph.Length: > 0 } glyph)
        {
            Ui.SetIcon(item, glyph.Glyph);
        }
        else if (command.Icon is { } icon && ContributedIconImage.Of(icon) is { } image)
        {
            item.Icon = new Image
            {
                Source = image,
                Width = 16,
                Height = 16
            };
        }

        return item;
    }
}
