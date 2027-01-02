using Microsoft.Extensions.Options;
using WpfStudio.Extensions.Installed;

namespace WpfStudio.Extensions.Gallery;

/// <summary>
/// The Open VSIX Gallery and the galleries the user added, which are kept in a file.
/// </summary>
/// <param name="client">Fetches lists and packages.</param>
/// <param name="paths">Where the galleries the user added are kept.</param>
public sealed class GalleryCatalog(HttpClient client, IOptions<ExtensionPaths> paths) : IGalleryCatalog
{
    private const string FileName = "galleries.json";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly OpenVsixGallery _builtIn = new(client);

    /// <inheritdoc/>
    public IReadOnlyList<GallerySource> Added { get; private set; } = [];

    /// <inheritdoc/>
    public IReadOnlyList<IExtensionGallery> Galleries => [_builtIn, .. Added.Select(source => new AtomGallery(client, source.Name, new Uri(source.Address)))];

    private string ListFile => Path.Combine(paths.Value.Installed, FileName);

    /// <inheritdoc/>
    public async Task OpenAsync(CancellationToken cancellationToken = default)
    {
        var read = await JsonFile.ReadAsync<List<GallerySource>>(ListFile, cancellationToken) ?? [];
        Added = [.. read.Where(source => ProblemOf(source).Length == 0)];
    }

    /// <inheritdoc/>
    public async Task<GalleryListing> ListAsync(CancellationToken cancellationToken = default)
    {
        var offers = new List<GalleryOffer>();
        var problems = new List<string>();
        foreach (var gallery in Galleries)
        {
            try
            {
                offers.AddRange((await gallery.ListAsync(cancellationToken)).Select(extension => new GalleryOffer(gallery, extension)));
            }
            catch (GalleryException error)
            {
                problems.Add(error.Message);
            }
        }

        return new GalleryListing([.. offers.OrderByDescending(offer => offer.Extension.Published)], problems);
    }

    /// <inheritdoc/>
    public async Task<string> AddAsync(GallerySource source, CancellationToken cancellationToken = default)
    {
        var problem = ProblemOf(source);
        if (problem.Length > 0)
        {
            return problem;
        }

        using var hold = await StoreLock.TakeAsync(paths.Value.Installed, Patience, cancellationToken);
        await OpenAsync(cancellationToken);
        if (Galleries.Any(gallery => gallery.Name.Equals(source.Name, StringComparison.OrdinalIgnoreCase)))
        {
            return $"There is already a gallery called {source.Name}.";
        }

        Added = [.. Added, source];
        await JsonFile.WriteAsync(ListFile, Added, cancellationToken);

        return "";
    }

    /// <inheritdoc/>
    public async Task RemoveAsync(GallerySource source, CancellationToken cancellationToken = default)
    {
        using var hold = await StoreLock.TakeAsync(paths.Value.Installed, Patience, cancellationToken);
        await OpenAsync(cancellationToken);
        Added = [.. Added.Where(current => current != source)];
        await JsonFile.WriteAsync(ListFile, Added, cancellationToken);
    }

    // Microsoft's Marketplace may be used by Microsoft's own products only, so its address is turned away here too.
    private static string ProblemOf(GallerySource source)
    {
        if (string.IsNullOrWhiteSpace(source.Name))
        {
            return "Give the gallery a name.";
        }

        if (!Uri.TryCreate(source.Address, UriKind.Absolute, out var address) || (address.Scheme != Uri.UriSchemeHttps && !address.IsLoopback))
        {
            return "Enter the address of the gallery's feed. It starts with https://.";
        }

        return address.Host.EndsWith("visualstudio.com", StringComparison.OrdinalIgnoreCase)
            ? "The terms of Visual Studio's Marketplace allow only Microsoft's products to use it."
            : "";
    }
}
