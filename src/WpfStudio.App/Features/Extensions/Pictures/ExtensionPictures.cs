using System.Collections.Concurrent;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Media;
using WpfStudio.Extensions.Gallery;
using WpfStudio.Extensions.Packages;

namespace WpfStudio.App.Features.Extensions.Pictures;

/// <inheritdoc cref="IExtensionPictures"/>
/// <param name="files">Fetches what isn't on this computer.</param>
public sealed class ExtensionPictures(IGalleryFiles files) : IExtensionPictures
{
    private const int MaxAtOnce = 6;
    private const int MaxScreenshots = 12;

    private static readonly PictureLimits IconLimits = new(MaxWidth: 192);

    // What is smaller is a badge or a logo.
    private static readonly PictureLimits ScreenshotLimits = new(MaxWidth: 1400, MinWidth: 240);

    private readonly ConcurrentDictionary<Uri, ImageSource> _icons = new();
    private readonly SemaphoreSlim _room = new(MaxAtOnce);

    /// <inheritdoc/>
    public async Task<ImageSource?> ReadIconAsync(GalleryExtension extension, CancellationToken cancellationToken = default)
    {
        if (extension.Icon is not { } address)
        {
            return null;
        }

        if (_icons.TryGetValue(address, out var known))
        {
            return known;
        }

        var icon = await FetchAsync(address, IconLimits, cancellationToken);
        if (icon is not null)
        {
            _icons[address] = icon;
        }

        return icon;
    }

    /// <inheritdoc/>
    public Task<ImageSource?> ReadIconAsync(string package, string icon, CancellationToken cancellationToken = default) =>
        icon.Length == 0
            ? Task.FromResult<ImageSource?>(null)
            : Task.Run(() => ReadFromPackage(package, icon), cancellationToken);

    /// <inheritdoc/>
    public async IAsyncEnumerable<ImageSource> ReadScreenshotsAsync(Uri readme, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var addresses = await FindScreenshotsAsync(readme, cancellationToken);
        var fetching = addresses
            .Take(MaxScreenshots)
            .Select(address => FetchAsync(address, ScreenshotLimits, cancellationToken))
            .ToList();
        foreach (var picture in fetching)
        {
            if (await picture is { } screenshot)
            {
                yield return screenshot;
            }
        }
    }

    private static ImageSource? ReadFromPackage(string package, string icon)
    {
        try
        {
            using var archive = VsixArchive.Open(package);

            return PictureReader.Read(archive.Read(icon), IconLimits);
        }
        catch (Exception error) when (error is InvalidVsixException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private async Task<IReadOnlyList<Uri>> FindScreenshotsAsync(Uri readme, CancellationToken cancellationToken = default)
    {
        try
        {
            var text = Encoding.UTF8.GetString(await files.ReadAsync(readme, cancellationToken));

            return await Task.Run(() => ReadmePictures.Of(text, readme), cancellationToken);
        }
        catch (GalleryException)
        {
            return [];
        }
    }

    private async Task<ImageSource?> FetchAsync(Uri address, PictureLimits limits, CancellationToken cancellationToken = default)
    {
        await _room.WaitAsync(cancellationToken);
        try
        {
            var content = await files.ReadAsync(address, cancellationToken);

            return await Task.Run(() => PictureReader.Read(content, limits), cancellationToken);
        }
        catch (GalleryException)
        {
            return null;
        }
        finally
        {
            _room.Release();
        }
    }
}
