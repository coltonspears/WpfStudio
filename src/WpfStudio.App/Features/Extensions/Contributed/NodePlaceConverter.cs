using System.Globalization;
using System.Windows.Data;
using WpfStudio.App.ViewModels;
using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.App.Features.Extensions.Contributed;

/// <summary>
/// Gives the place in the menus that belongs to what is selected in the Solution Explorer.
/// </summary>
[ValueConversion(typeof(ExplorerNodeKind), typeof(string))]
public sealed class NodePlaceConverter : IValueConverter
{
    /// <summary>
    /// The one converter the views share.
    /// </summary>
    public static NodePlaceConverter Instance { get; } = new();

    /// <inheritdoc/>
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        ExplorerNodeKind.Solution => MenuPlaces.SolutionContext,
        ExplorerNodeKind.Project  => MenuPlaces.ProjectContext,
        ExplorerNodeKind.Folder   => MenuPlaces.FolderContext,
        ExplorerNodeKind.File     => MenuPlaces.FileContext,
        _                         => null
    };

    /// <inheritdoc/>
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
