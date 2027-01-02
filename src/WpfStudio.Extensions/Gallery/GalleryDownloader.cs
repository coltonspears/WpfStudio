namespace WpfStudio.Extensions.Gallery;

/// <summary>
/// What all galleries share: reading an address with limits, and failures in words for the user.
/// </summary>
internal sealed class GalleryDownloader(HttpClient client, string galleryName)
{
    /// <summary>
    /// The largest package that is fetched. It is the largest one the Open VSIX Gallery accepts.
    /// </summary>
    public const long MaxPackageBytes = 500_000_000;

    private const int MaxListBytes = 32 * 1024 * 1024;

    /// <summary>
    /// The content of a list or page.
    /// </summary>
    public async Task<byte[]> ReadAsync(Uri address, CancellationToken cancellationToken = default)
    {
        using var content = new MemoryStream();
        await CopyAsync(address, content, MaxListBytes, null, cancellationToken);

        return content.ToArray();
    }

    /// <summary>
    /// Copies what an address holds to a stream.
    /// </summary>
    public async Task CopyAsync(Uri address, Stream destination, long limit, IProgress<double>? progress, CancellationToken cancellationToken = default)
    {
        // A package is code, so it must arrive unchanged. Plain HTTP is for a gallery on this computer only.
        if (address.Scheme != Uri.UriSchemeHttps && !address.IsLoopback)
        {
            throw new GalleryException($"{galleryName} offers \"{address}\" without encryption, so WpfStudio doesn't fetch it.");
        }

        try
        {
            using var response = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            var length = response.Content.Headers.ContentLength;
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            await CopyAsync(source, destination, limit, length, progress, cancellationToken);
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            throw new GalleryException($"{galleryName} can't be reached: {error.Message}", error);
        }
        catch (TaskCanceledException error) when (!cancellationToken.IsCancellationRequested)
        {
            throw new GalleryException($"{galleryName} didn't answer in time.", error);
        }
    }

    private async Task CopyAsync(Stream source, Stream destination, long limit, long? length, IProgress<double>? progress, CancellationToken cancellationToken = default)
    {
        var buffer = new byte[81920];
        var total = 0L;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
        {
            total += read;
            if (total > limit)
            {
                throw new GalleryException($"{galleryName} sent more than the {limit / 1_000_000:N0} MB that are allowed.");
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            if (length > 0)
            {
                progress?.Report(Math.Min(1, (double)total / length.Value));
            }
        }
    }
}
