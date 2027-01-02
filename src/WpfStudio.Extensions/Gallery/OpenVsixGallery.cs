using System.Text.Json;
using WpfStudio.Extensions.Analysis;
using WpfStudio.Extensions.Packages;

namespace WpfStudio.Extensions.Gallery;

/// <summary>
/// The Open VSIX Gallery, where publishers put their Visual Studio extensions themselves. Its list and its pages are public
/// JSON. The gallery is not the one of VS Code extensions with a similar name, Open VSX.
/// </summary>
public sealed class OpenVsixGallery(HttpClient client) : IExtensionGallery
{
    private static readonly Uri Root = new("https://www.vsixgallery.com/");

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    private readonly GalleryDownloader _downloader = new(client, "The Open VSIX Gallery");

    /// <inheritdoc/>
    public string Name => "Open VSIX Gallery";

    /// <inheritdoc/>
    public Uri Address => Root;

    /// <inheritdoc/>
    public async Task<IReadOnlyList<GalleryExtension>> ListAsync(CancellationToken cancellationToken = default)
    {
        var items = Parse<List<ListedItem>>(await _downloader.ReadAsync(new Uri(Root, "api"), cancellationToken)) ?? [];

        return
        [
            .. items
                .Select(ToExtension)
                .OfType<GalleryExtension>()
                .Where(extension => !PublisherPolicy.IsRefused(extension.Author))
        ];
    }

    /// <inheritdoc/>
    public async Task<GalleryDetails?> GetDetailsAsync(GalleryExtension extension, CancellationToken cancellationToken = default)
    {
        var page = new Uri(Root, $"api/{Uri.EscapeDataString(extension.Id)}");
        var item = Parse<DetailedItem>(await _downloader.ReadAsync(page, cancellationToken));
        if (item is null)
        {
            return null;
        }

        var targets = (item.InstallationTargets ?? [])
            .Select(target => new VsixInstallationTarget(target.Identifier ?? "", VersionRange.Parse(target.VersionRange), target.ProductArchitecture));

        return new GalleryDetails(item.License ?? "", [.. targets], AddressOf(item.Repo))
        {
            TargetNames = item.FriendlyTargets ?? [],
            PackageSize = item.FormattedFileSize ?? "",
            Readme = AddressOf(item.ReadmeUrl),
            Issues = AddressOf(item.IssueTracker),
            ReleaseNotes = AddressOf(item.ReleaseNotesUrl)
        };
    }

    /// <inheritdoc/>
    public Task DownloadAsync(GalleryExtension extension, Stream destination, IProgress<double>? progress = null, CancellationToken cancellationToken = default) =>
        _downloader.CopyAsync(extension.Download, destination, GalleryDownloader.MaxPackageBytes, progress, cancellationToken);

    // Everything the gallery links is on the gallery itself. An entry that leads elsewhere is left out.
    private static GalleryExtension? ToExtension(ListedItem item)
    {
        if (string.IsNullOrEmpty(item.Id)
            || !Uri.TryCreate(Root, item.DownloadLink, out var download)
            || download.Host != Root.Host
            || item.DownloadLink is null)
        {
            return null;
        }

        return new GalleryExtension(item.Id, item.Name ?? item.Id, item.Author ?? "", item.Version ?? "", download)
        {
            Description = item.Description ?? "",
            Tags = (item.Tags ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            Icon = item.Icon is null ? null : new Uri(Root, item.Icon),
            Page = item.DetailsLink is null ? null : new Uri(Root, item.DetailsLink),
            Published = item.DatePublished
        };
    }

    private static Uri? AddressOf(string? text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var address) && address.Scheme is "https" or "http" ? address : null;

    private static T? Parse<T>(byte[] content)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(content, Options);
        }
        catch (JsonException error)
        {
            throw new GalleryException("The Open VSIX Gallery answered with something that can't be read.", error);
        }
    }

    private sealed record ListedItem(
        string? Id,
        string? Name,
        string? Description,
        string? Author,
        string? Version,
        string? Icon,
        string? Tags,
        DateTimeOffset? DatePublished,
        string? DetailsLink,
        string? DownloadLink);

    private sealed record DetailedItem(
        string? License,
        string? Repo,
        IReadOnlyList<TargetItem>? InstallationTargets,
        IReadOnlyList<string>? FriendlyTargets,
        string? FormattedFileSize,
        string? ReadmeUrl,
        string? IssueTracker,
        string? ReleaseNotesUrl);

    private sealed record TargetItem(string? Identifier, string? VersionRange, string? ProductArchitecture);
}
