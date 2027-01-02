using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using WpfStudio.App.Controls;
using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.App.Features.Extensions.Contributed;

/// <summary>
/// Turns a command into the picture on its button, or its title when it has none.
/// </summary>
[ValueConversion(typeof(ContributedCommand), typeof(UIElement))]
public sealed class ContributedIconConverter : IValueConverter
{
    /// <summary>
    /// The one converter the views share.
    /// </summary>
    public static ContributedIconConverter Instance { get; } = new();

    /// <inheritdoc/>
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        ContributedCommand { Icon: { Glyph.Length: > 0 } icon }                                             => new Glyph { Kind = icon.Glyph, Width = 16, Height = 16 },
        ContributedCommand { Icon: { } icon } when ContributedIconImage.Of(icon) is { } image => new Image { Source = image, Width = 16, Height = 16 },
        ContributedCommand command                                                            => new TextBlock { Text = command.Title },
        _                                                                                     => null
    };

    /// <inheritdoc/>
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
