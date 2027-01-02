using System.Globalization;
using System.Windows.Data;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Features.Extensions.Explorer;

/// <summary>
/// Gives the tree what is below a node. Takes the node, what extensions add, and a number that changes when they add something else.
/// </summary>
public sealed class RowsConverter : IMultiValueConverter
{
    /// <summary>
    /// The one converter the views share.
    /// </summary>
    public static RowsConverter Instance { get; } = new();

    /// <inheritdoc/>
    public object? Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture) => values switch
    {
        [ExplorerNode node, IAddedEntries added, ..] => added.RowsOf(node),
        [ExplorerNode node, ..]                      => node.Children,
        _                                            => null
    };

    /// <inheritdoc/>
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
