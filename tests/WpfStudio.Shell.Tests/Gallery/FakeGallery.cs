using WpfStudio.Extensions.Gallery;

namespace WpfStudio.Shell.Tests.Gallery;

/// <summary>
/// A gallery that tells the details a test gives it, when the test lets it.
/// </summary>
internal sealed class FakeGallery : IExtensionGallery, IGalleryCatalog
{
    private readonly List<GalleryOffer> _offers = [];

    public string Name => "Test gallery";

    public Uri Address { get; } = new("https://gallery.test/");

    public Func<GalleryExtension, Task<GalleryDetails?>> Details { get; set; } = _ => Task.FromResult<GalleryDetails?>(null);

    public List<string> Asked { get; } = [];

    public Func<CancellationToken, Task> Wait { get; set; } = _ => Task.CompletedTask;

    public int Listings { get; private set; }

    public IReadOnlyList<IExtensionGallery> Galleries => [this];

    public IReadOnlyList<GallerySource> Added => [];

    public void Offer(string name, string author = "Somebody", int daysOld = 0, params string[] tags) =>
        _offers.Add(new GalleryOffer(this, new GalleryExtension(name, name, author, "1.0", new Uri("https://gallery.test/package.vsix"))
        {
            Tags = tags,
            Published = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(-daysOld)
        }));

    public Task OpenAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<GalleryDetails?> GetDetailsAsync(GalleryExtension extension, CancellationToken cancellationToken = default)
    {
        Asked.Add(extension.Name);

        return Details(extension);
    }

    public Task DownloadAsync(GalleryExtension extension, Stream destination, IProgress<double>? progress = null, CancellationToken cancellationToken = default) =>
        throw new GalleryException("The gallery is closed.");

    public Task<string> AddAsync(GallerySource source, CancellationToken cancellationToken = default) => Task.FromResult("");

    public Task RemoveAsync(GallerySource source, CancellationToken cancellationToken = default) => Task.CompletedTask;

    Task<IReadOnlyList<GalleryExtension>> IExtensionGallery.ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<GalleryExtension>>([.. _offers.Select(offer => offer.Extension)]);

    async Task<GalleryListing> IGalleryCatalog.ListAsync(CancellationToken cancellationToken)
    {
        Listings++;
        await Wait(cancellationToken);

        return new GalleryListing(_offers, []);
    }
}
