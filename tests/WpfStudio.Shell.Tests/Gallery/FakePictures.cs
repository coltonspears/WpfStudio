using System.Runtime.CompilerServices;
using System.Windows.Media;
using WpfStudio.App.Features.Extensions.Pictures;
using WpfStudio.Extensions.Gallery;

namespace WpfStudio.Shell.Tests.Gallery;

/// <summary>
/// Draws pictures itself, and remembers what it was asked for.
/// </summary>
internal sealed class FakePictures : IExtensionPictures
{
    public List<string> Asked { get; } = [];

    public int Screenshots { get; init; }

    public Task<ImageSource?> ReadIconAsync(GalleryExtension extension, CancellationToken cancellationToken = default)
    {
        Asked.Add(extension.Name);

        return Task.FromResult<ImageSource?>(new DrawingImage());
    }

    public Task<ImageSource?> ReadIconAsync(string package, string icon, CancellationToken cancellationToken = default) => Task.FromResult<ImageSource?>(null);

    public async IAsyncEnumerable<ImageSource> ReadScreenshotsAsync(Uri readme, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        for (var index = 0; index < Screenshots; index++)
        {
            await Task.Yield();
            yield return new DrawingImage();
        }
    }
}
