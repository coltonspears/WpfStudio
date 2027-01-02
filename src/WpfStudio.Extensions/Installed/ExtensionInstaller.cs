using Microsoft.Extensions.Options;
using WpfStudio.Extensions.Analysis;
using WpfStudio.Extensions.Gallery;
using WpfStudio.Extensions.Packages;

namespace WpfStudio.Extensions.Installed;

/// <summary>
/// Fetches packages into a folder of its own, has them judged and hands them to the store.
/// </summary>
/// <param name="store">The extensions on this computer.</param>
/// <param name="checker">Judges a package.</param>
/// <param name="paths">Where fetched packages go.</param>
public sealed class ExtensionInstaller(IExtensionStore store, ICompatibilityChecker checker, IOptions<ExtensionPaths> paths) : IExtensionInstaller
{
    private readonly string _downloads = paths.Value.Downloads;

    /// <inheritdoc/>
    public async Task<PackageReview> DownloadAsync(GalleryOffer offer, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(_downloads);
        var file = Path.Combine(_downloads, $"{Guid.NewGuid():N}.vsix");
        try
        {
            await using (var target = File.Create(file))
            {
                await offer.Gallery.DownloadAsync(offer.Extension, target, progress, cancellationToken);
            }

            return await ReviewAsync(file, offer.Gallery.Name, cancellationToken);
        }
        catch
        {
            File.Delete(file);
            throw;
        }
    }

    /// <inheritdoc/>
    public Task<PackageReview> OpenAsync(string file, CancellationToken cancellationToken = default) => ReviewAsync(file, "", cancellationToken);

    /// <inheritdoc/>
    public async Task<InstallResult> InstallAsync(PackageReview review, CancellationToken cancellationToken = default)
    {
        if (!review.Report.CanInstall)
        {
            return InstallResult.Failed(review.Report.Summary);
        }

        var options = new InstallOptions
        {
            Gallery = review.Gallery,
            Compatibility = review.Report.Summary,
            CheckedAgainst = checker.Platform
        };
        var result = await store.InstallAsync(review.File, options, cancellationToken);
        Discard(review);

        return result;
    }

    /// <inheritdoc/>
    public async Task<InstalledExtension?> CheckAgainAsync(InstalledExtension extension, CancellationToken cancellationToken = default)
    {
        var package = store.PackageOf(extension);
        if (extension.CheckedAgainst == checker.Platform || !File.Exists(package))
        {
            return null;
        }

        var report = await Task.Run(() => checker.Check(VsixInspector.Inspect(package)), cancellationToken);

        return extension with { Compatibility = report.Summary, CheckedAgainst = checker.Platform };
    }

    /// <inheritdoc/>
    public void Discard(PackageReview review)
    {
        if (Path.GetDirectoryName(review.File) is not { } folder || !folder.Equals(_downloads, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            File.Delete(review.File);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A virus scanner may still hold it. It is a copy that nothing uses.
        }
    }

    private Task<PackageReview> ReviewAsync(string file, string gallery, CancellationToken cancellationToken = default) => Task.Run(
        () =>
        {
            var contents = VsixInspector.Inspect(file);

            return new PackageReview(file, contents, checker.Check(contents), gallery);
        },
        cancellationToken);
}
