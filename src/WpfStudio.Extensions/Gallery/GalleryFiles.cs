namespace WpfStudio.Extensions.Gallery;

/// <inheritdoc cref="IGalleryFiles"/>
/// <param name="client">Fetches the files.</param>
public sealed class GalleryFiles(HttpClient client) : IGalleryFiles
{
    private const long MaxBytes = 12_000_000;

    private readonly GalleryDownloader _downloader = new(client, "The extension's publisher");

    /// <inheritdoc/>
    public async Task<byte[]> ReadAsync(Uri address, CancellationToken cancellationToken = default)
    {
        using var content = new MemoryStream();
        await _downloader.CopyAsync(address, content, MaxBytes, null, cancellationToken);

        return content.ToArray();
    }
}
