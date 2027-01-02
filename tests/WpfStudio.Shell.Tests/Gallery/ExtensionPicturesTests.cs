using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfStudio.App.Features.Extensions.Pictures;
using WpfStudio.Extensions.Gallery;

namespace WpfStudio.Shell.Tests.Gallery;

public sealed class ExtensionPicturesTests
{
    private const string Site = "https://gallery.test/";

    private readonly CannedFiles _files = new();

    [Fact]
    public async Task ReadIconAsyncFetchesAnIconOnce()
    {
        _files.Content[Site + "icon.png"] = NewPicture(width: 32);
        var pictures = new ExtensionPictures(_files);

        var first = await pictures.ReadIconAsync(NewExtension());
        var second = await pictures.ReadIconAsync(NewExtension());

        Assert.NotNull(first);
        Assert.Same(first, second);
        Assert.Equal([Site + "icon.png"], _files.Asked);
    }

    [Fact]
    public async Task ReadIconAsyncHasNothingWhenTheIconIsMissing() =>
        Assert.Null(await new ExtensionPictures(_files).ReadIconAsync(NewExtension()));

    [Fact]
    public async Task ReadScreenshotsAsyncKeepsTheirOrderAndLeavesOutWhatIsNone()
    {
        _files.Content[Site + "readme.md"] = Encoding.UTF8.GetBytes("![](wide.png) ![](missing.png) ![](logo.png) ![](wider.png)");
        _files.Content[Site + "wide.png"] = NewPicture(width: 300);
        _files.Content[Site + "logo.png"] = NewPicture(width: 60);
        _files.Content[Site + "wider.png"] = NewPicture(width: 500);
        var widths = new List<int>();

        await foreach (var screenshot in new ExtensionPictures(_files).ReadScreenshotsAsync(new Uri(Site + "readme.md")))
        {
            widths.Add(Assert.IsAssignableFrom<BitmapSource>(screenshot).PixelWidth);
        }

        Assert.Equal([300, 500], widths);
    }

    private static GalleryExtension NewExtension() => new("One", "One", "Somebody", "1.0", new Uri(Site + "one.vsix"))
    {
        Icon = new Uri(Site + "icon.png")
    };

    private static byte[] NewPicture(int width)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, 20, 96, 96, PixelFormats.Gray8, null, new byte[width * 20], width)));
        using var stream = new MemoryStream();
        encoder.Save(stream);

        return stream.ToArray();
    }

    private sealed class CannedFiles : IGalleryFiles
    {
        private readonly List<string> _asked = [];

        public Dictionary<string, byte[]> Content { get; } = [];

        public IReadOnlyList<string> Asked => _asked;

        public Task<byte[]> ReadAsync(Uri address, CancellationToken cancellationToken = default)
        {
            lock (_asked)
            {
                _asked.Add(address.AbsoluteUri);
            }

            return Content.TryGetValue(address.AbsoluteUri, out var content)
                ? Task.FromResult(content)
                : Task.FromException<byte[]>(new GalleryException("It isn't there."));
        }
    }
}
