using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WpfStudio.App.Behaviors;

/// <summary>
/// Remembers which groups of a list are folded, by their names. The list makes its group headers anew whenever its rows change,
/// which in Problems is after every few characters typed, and each would open again.
/// </summary>
public static class GroupFolding
{
    /// <summary>Set on the <see cref="Expander"/> of a group's header to the group's name.</summary>
    public static readonly DependencyProperty NameProperty = DependencyProperty.RegisterAttached("Name", typeof(object), typeof(GroupFolding), new PropertyMetadata(null, NameChanged));
    public static void SetName(DependencyObject target, object? value) => target.SetValue(NameProperty, value);
    public static object? GetName(DependencyObject target) => target.GetValue(NameProperty);

    // On the list: the names of its folded groups.
    private static readonly DependencyProperty FoldedProperty = DependencyProperty.RegisterAttached("Folded", typeof(HashSet<object>), typeof(GroupFolding));

    private static void NameChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not Expander expander) return;
        expander.Loaded -= Restore;
        expander.Expanded -= Remember;
        expander.Collapsed -= Remember;
        // A header that is used again for another group, as scrolling does, must not take the first one's fold for that one's.
        if (Folded(expander) is { } folded) expander.IsExpanded = !folded.Contains(NameOf(expander));
        expander.Loaded += Restore;
        expander.Expanded += Remember;
        expander.Collapsed += Remember;
    }

    private static void Restore(object sender, RoutedEventArgs args)
    {
        var expander = (Expander)sender;
        if (Folded(expander) is { } folded) expander.IsExpanded = !folded.Contains(NameOf(expander));
    }

    private static void Remember(object sender, RoutedEventArgs args)
    {
        var expander = (Expander)sender;
        // While a header is being made the list itself opens it, which is not the user's doing.
        if (!expander.IsLoaded || !ReferenceEquals(args.OriginalSource, expander) || Folded(expander) is not { } folded) return;
        if (expander.IsExpanded) folded.Remove(NameOf(expander));
        else folded.Add(NameOf(expander));
    }

    private static object NameOf(Expander expander) => GetName(expander) ?? "";

    private static HashSet<object>? Folded(Expander expander)
    {
        DependencyObject? element = expander;
        while (element is not null and not ItemsControl) element = VisualTreeHelper.GetParent(element);
        if (element is null) return null;
        if (element.GetValue(FoldedProperty) is HashSet<object> folded) return folded;
        folded = [];
        element.SetValue(FoldedProperty, folded);
        return folded;
    }
}
