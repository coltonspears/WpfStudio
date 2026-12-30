using System.Collections;
using System.Globalization;
using System.Windows.Data;

namespace WpfStudio.App.Controls;

/// <summary>
/// The first row of a group, for a header that shows what all rows of the group have in common. A binding to "Items[0]" does that too,
/// but it also watches the rows, and fails for each header on the screen whenever the list is filled again.
/// </summary>
public sealed class FirstItemConverter : IValueConverter
{
    /// <inheritdoc/>
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        (value as IEnumerable)?.Cast<object>().FirstOrDefault();

    /// <inheritdoc/>
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
