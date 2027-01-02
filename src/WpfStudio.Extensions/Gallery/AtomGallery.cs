using System.Xml;
using System.Xml.Linq;
using WpfStudio.Extensions.Analysis;

namespace WpfStudio.Extensions.Gallery;

/// <summary>
/// A gallery of a company or a person in the form that Microsoft documents for Visual Studio's private galleries: an Atom
/// feed whose entries carry the extension's identifier and version.
/// </summary>
/// <param name="client">Fetches the feed and the packages.</param>
/// <param name="name">What the user calls it.</param>
/// <param name="feed">The feed's address.</param>
public sealed class AtomGallery(HttpClient client, string name, Uri feed) : IExtensionGallery
{
    private static readonly XNamespace Atom = "http://www.w3.org/2005/Atom";
    private static readonly XNamespace Vsix = "http://schemas.microsoft.com/developer/vsx-syndication-schema/2010";

    private readonly GalleryDownloader _downloader = new(client, name);

    /// <inheritdoc/>
    public string Name => name;

    /// <inheritdoc/>
    public Uri Address => feed;

    /// <inheritdoc/>
    public async Task<IReadOnlyList<GalleryExtension>> ListAsync(CancellationToken cancellationToken = default)
    {
        var root = Parse(await _downloader.ReadAsync(feed, cancellationToken));

        return
        [
            .. root
                .Elements(Atom + "entry")
                .Select(ToExtension)
                .OfType<GalleryExtension>()
                .Where(extension => !PublisherPolicy.IsRefused(extension.Author))
        ];
    }

    /// <inheritdoc/>
    public Task<GalleryDetails?> GetDetailsAsync(GalleryExtension extension, CancellationToken cancellationToken = default) =>
        Task.FromResult<GalleryDetails?>(null);

    /// <inheritdoc/>
    public Task DownloadAsync(GalleryExtension extension, Stream destination, IProgress<double>? progress = null, CancellationToken cancellationToken = default) =>
        _downloader.CopyAsync(extension.Download, destination, GalleryDownloader.MaxPackageBytes, progress, cancellationToken);

    private XElement Parse(byte[] content)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null
        };
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(content), settings);
            if (XDocument.Load(reader).Root is { } root && root.Name == Atom + "feed")
            {
                return root;
            }
        }
        catch (XmlException error)
        {
            throw new GalleryException($"{name} answered with something that can't be read.", error);
        }

        throw new GalleryException($"{name} isn't an extension gallery: its address doesn't hold an Atom feed.");
    }

    private GalleryExtension? ToExtension(XElement entry)
    {
        var extension = entry.Element(Vsix + "Vsix");
        var id = extension?.Element(Vsix + "Id")?.Value ?? entry.Element(Atom + "id")?.Value ?? "";
        if (id.Length == 0 || AddressOf(entry.Element(Atom + "content")?.Attribute("src")) is not { } download)
        {
            return null;
        }

        return new GalleryExtension(
            id,
            entry.Element(Atom + "title")?.Value ?? id,
            entry.Element(Atom + "author")?.Element(Atom + "name")?.Value ?? "",
            extension?.Element(Vsix + "Version")?.Value ?? "",
            download)
        {
            Description = entry.Element(Atom + "summary")?.Value ?? "",
            Icon = LinkOf(entry, "icon"),
            Page = LinkOf(entry, "alternate"),
            Published = DateTimeOffset.TryParse(entry.Element(Atom + "updated")?.Value, out var published) ? published : null
        };
    }

    private Uri? LinkOf(XElement entry, string relation) =>
        AddressOf(entry.Elements(Atom + "link").FirstOrDefault(link => link.Attribute("rel")?.Value == relation)?.Attribute("href"));

    private Uri? AddressOf(XAttribute? attribute) =>
        attribute is not null && Uri.TryCreate(feed, attribute.Value, out var address) ? address : null;
}
