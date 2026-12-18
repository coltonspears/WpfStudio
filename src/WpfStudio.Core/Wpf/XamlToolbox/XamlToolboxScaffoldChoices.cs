namespace WpfStudio.Core.Wpf.XamlToolbox;

/// <summary>A template of New WPF item: its title, a line about it, its icon, and why it cannot be used in this project, if it cannot.</summary>
public sealed record XamlToolboxScaffoldChoice(ScaffoldKind Kind, string Title, string Detail, string Icon, string? Unavailable = null)
{
    public bool IsAvailable => Unavailable is null;
    /// <summary>The line shown under the title: the reason when the template cannot be used, otherwise what it creates.</summary>
    public string Note => Unavailable ?? Detail;
}

/// <summary>The templates New WPF item lists, each new one directly after the existing template closest in kind.</summary>
public static class XamlToolboxScaffoldChoices
{
    /// <summary>
    /// The list for a project that does (true) or does not (false) reference Microsoft.Xaml.Behaviors.Wpf; null when that is
    /// not known, and creating the behavior checks the project file instead.
    /// </summary>
    public static IReadOnlyList<XamlToolboxScaffoldChoice> For(bool? hasBehaviors) =>
    [
        new(ScaffoldKind.ViewAndViewModel, "View + view model", "XAML view with code-behind and a paired ObservableObject view model", "Window"),
        new(ScaffoldKind.ViewAndPlainViewModel, "View + plain view model", "The same pair with an INotifyPropertyChanged view model and no package", "Window"),
        new(ScaffoldKind.UserControl, "User control", "Reusable XAML control with code-behind", "Markup"),
        new(ScaffoldKind.Window, "Window", "A top-level window with code-behind", "Window"),
        new(ScaffoldKind.Page, "Page", "A page for a Frame or NavigationWindow, with code-behind", "Artboard"),
        new(ScaffoldKind.CustomControl, "Custom control", "A lookless Control with its default style in Themes/Generic.xaml", "Frame"),
        new(ScaffoldKind.ViewModel, "View model", "ObservableObject using CommunityToolkit source generators", "Braces"),
        new(ScaffoldKind.ResourceDictionary, "Resource dictionary", "Shared brushes, styles and templates", "Layers"),
        new(ScaffoldKind.Converter, "Value converter", "IValueConverter for bindings", "Swap"),
        new(ScaffoldKind.AttachedProperty, "Attached property", "A static class declaring an attached property with its change handler", "Link"),
        new(ScaffoldKind.Behavior, "Behavior", "A Behavior<FrameworkElement> from Microsoft.Xaml.Behaviors.Wpf", "Interact",
            hasBehaviors == false ? "Needs the Microsoft.Xaml.Behaviors.Wpf package. Add it in NuGet packages first." : null),
    ];
}
