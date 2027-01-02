using System.Globalization;
using System.Windows.Data;

namespace WpfStudio.App.Features.Extensions;

/// <summary>
/// Gives the words for a topic. The empty one stands for everything.
/// </summary>
[ValueConversion(typeof(string), typeof(string))]
public sealed class TopicTitleConverter : IValueConverter
{
    /// <summary>
    /// The one converter the views share.
    /// </summary>
    public static TopicTitleConverter Instance { get; } = new();

    /// <inheritdoc/>
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is string { Length: > 0 } topic ? topic : "All";

    /// <inheritdoc/>
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
