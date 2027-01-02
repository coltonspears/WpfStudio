using System.Globalization;
using System.Windows.Data;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Features.Extensions.Explorer;

/// <summary>
/// Says that nothing is selected while a row of an extension is, because the commands for files can do nothing with it.
/// </summary>
[ValueConversion(typeof(ExplorerNode), typeof(object))]
public sealed class OwnNodeConverter : IValueConverter
{
    /// <summary>
    /// The one converter the views share.
    /// </summary>
    public static OwnNodeConverter Instance { get; } = new();

    /// <inheritdoc/>
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value;

    /// <inheritdoc/>
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value as ExplorerNode;
}
