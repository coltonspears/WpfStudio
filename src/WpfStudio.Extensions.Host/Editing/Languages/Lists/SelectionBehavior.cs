using System.Windows;
using System.Windows.Controls;

namespace WpfStudio.Extensions.Host.Editing.Languages.Lists;

/// <summary>
/// Keeps the selected entry of a list in sight.
/// </summary>
internal static class SelectionBehavior
{
    /// <summary>
    /// Whether a list does so.
    /// </summary>
    public static readonly DependencyProperty KeepsInViewProperty = DependencyProperty.RegisterAttached(
        "KeepsInView",
        typeof(bool),
        typeof(SelectionBehavior),
        new PropertyMetadata(false, OnKeepsInViewChanged));

    /// <summary>
    /// Whether a list does so.
    /// </summary>
    /// <param name="list">The list.</param>
    [AttachedPropertyBrowsableForType(typeof(ListBox))]
    public static bool GetKeepsInView(ListBox list) => (bool)list.GetValue(KeepsInViewProperty);

    /// <summary>
    /// Sets whether a list does so.
    /// </summary>
    /// <param name="list">The list.</param>
    /// <param name="value">Whether it does.</param>
    public static void SetKeepsInView(ListBox list, bool value) => list.SetValue(KeepsInViewProperty, value);

    private static void OnKeepsInViewChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ListBox list)
        {
            return;
        }

        if (e.NewValue is true)
        {
            list.SelectionChanged += OnSelectionChanged;
        }
        else
        {
            list.SelectionChanged -= OnSelectionChanged;
        }
    }

    private static void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: { } selected } list)
        {
            list.ScrollIntoView(selected);
        }
    }
}
