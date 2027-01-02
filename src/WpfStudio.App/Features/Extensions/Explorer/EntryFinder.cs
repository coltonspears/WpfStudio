using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace WpfStudio.App.Features.Extensions.Explorer;

/// <summary>
/// Finds the row of an extension that an event in the tree is about.
/// </summary>
internal static class EntryFinder
{
    /// <summary>
    /// The row that an element is in. Null when it is in none, in one of the tree's own, or in something that does its own thing, such as
    /// the arrow that opens a row.
    /// </summary>
    /// <param name="source">The element.</param>
    /// <param name="tree">The tree.</param>
    public static EntryRow? EntryAt(this object? source, TreeView tree)
    {
        for (var element = source as DependencyObject; element is not null && !ReferenceEquals(element, tree); element = ParentOf(element))
        {
            if (element is ButtonBase or ScrollBar)
            {
                return null;
            }

            if (element is TreeViewItem row)
            {
                return row.DataContext as EntryRow;
            }
        }

        return null;
    }

    private static DependencyObject? ParentOf(DependencyObject element) => element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
}
