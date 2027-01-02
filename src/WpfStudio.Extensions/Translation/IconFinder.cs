using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Menus;

namespace WpfStudio.Extensions.Translation;

/// <summary>
/// Finds the picture of a command in its table's strips of icons, or in WpfStudio's own icons.
/// </summary>
internal sealed class IconFinder
{
    private readonly IReadOnlyList<CommandIconStrip> _strips;
    private readonly Dictionary<CommandIconStrip, byte[]> _files = [];

    public IconFinder(IReadOnlyList<CommandIconStrip> strips)
    {
        _strips = strips;
    }

    public ContributedIcon? Find(CommandKey? icon)
    {
        if (icon is not { } key)
        {
            return null;
        }

        if (key.Set == CommandSets.ImageCatalog)
        {
            return CatalogIcons.GlyphOf(key.Id) is { } glyph ? new ContributedIcon { Glyph = glyph } : null;
        }

        if (_strips.FirstOrDefault(strip => strip.Set == key.Set) is not { } found || key.Id < 1)
        {
            return null;
        }

        if (!_files.TryGetValue(found, out var file))
        {
            file = found.ToBitmapFile();
            _files[found] = file;
        }

        return new ContributedIcon
        {
            Image = file,
            Left = (key.Id - 1) * found.CellWidth,
            Width = found.CellWidth,
            Height = found.CellHeight
        };
    }
}
