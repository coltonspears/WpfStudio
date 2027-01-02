using System.Globalization;
using System.Windows.Data;
using WpfStudio.App.Features.Documents;
using WpfStudio.App.Features.Extensions.Contributed;
using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.App.Features.Extensions.Explorer;

/// <summary>
/// Chooses the picture of a row. Takes its picture, the one while it is open, whether it is open, and how many rows are below it.
/// </summary>
public sealed class RowPictureConverter : IMultiValueConverter
{
    private const string Folder = "Folder";
    private const string OpenFolder = "FolderOpen";

    /// <summary>
    /// The one converter the views share.
    /// </summary>
    public static RowPictureConverter Instance { get; } = new();

    /// <inheritdoc/>
    public object Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        var isOpen = values.ElementAtOrDefault(2) is true;
        var isFolder = values.ElementAtOrDefault(3) is > 0;

        return (isOpen ? values.ElementAtOrDefault(1) : values.FirstOrDefault()) is ContributedIcon icon
            ? PictureOf(icon)
            : new RowPicture(File: isFolder ? Folder : FileTypes.PlainText.Icon);
    }

    /// <inheritdoc/>
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();

    // A folder looks like the others in the tree, which look the same whether they are open or not.
    private static RowPicture PictureOf(ContributedIcon icon) => icon switch
    {
        { FileName.Length: > 0 }        => new RowPicture(File: FileTypes.For(icon.FileName).Icon),
        { Glyph: Folder or OpenFolder } => new RowPicture(File: Folder),
        { Glyph.Length: > 0 }           => new RowPicture(Glyph: icon.Glyph),
        _                               => new RowPicture(Image: ContributedIconImage.Of(icon))
    };
}
