using System.IO;
using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Imaging;
using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.Extensions.Host.NewModel.Commands;

/// <summary>
/// Finds the pictures that an extension names: files of its own in the folder Images, and WpfStudio's icons for all others.
/// </summary>
/// <param name="folder">The folder of the extension.</param>
internal sealed class ModelIcons(string folder)
{
    /// <summary>
    /// The picture of a command.
    /// </summary>
    /// <param name="moniker">Its name. Null for none.</param>
    public ContributedIcon? Of(ImageMoniker? moniker)
    {
        if (moniker?.ToString() is not { Length: > 0 } name)
        {
            return null;
        }

        return FindPicture(name) is { } own
            ? new ContributedIcon { Image = File.ReadAllBytes(own) }
            : new ContributedIcon { Glyph = KnownImages.GlyphOf(name) };
    }

    // Such a file is named after its size, as in Logo.16.16.png.
    private string? FindPicture(string name)
    {
        var images = new DirectoryInfo(Path.Combine(folder, "Images"));
        if (!images.Exists)
        {
            return null;
        }

        return images
            .EnumerateFiles($"{name}.*")
            .Select(file => file.FullName)
            .Where(file => file.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }
}
