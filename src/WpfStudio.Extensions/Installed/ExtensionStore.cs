using Microsoft.Extensions.Options;
using WpfStudio.Extensions.Packages;

namespace WpfStudio.Extensions.Installed;

/// <summary>
/// Keeps each extension in a folder of its own with a list beside them. Folders are never changed once they are filled: an
/// update gets a new one, because Windows holds the files of a loaded extension.
/// </summary>
/// <param name="paths">The folder for them all.</param>
public sealed class ExtensionStore(IOptions<ExtensionPaths> paths) : IExtensionStore
{
    private const string ListName = "extensions.json";
    private const string IndexName = ".wpfstudio-index.json";

    // Another window may be unpacking a large package.
    private static readonly TimeSpan PatienceToChange = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PatienceToOpen = TimeSpan.FromSeconds(2);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private List<InstalledExtension> _extensions = [];

    /// <inheritdoc/>
    public string Root => paths.Value.Installed;

    /// <inheritdoc/>
    public IReadOnlyList<InstalledExtension> Extensions => _extensions;

    private string ListFile => Path.Combine(Root, ListName);

    /// <inheritdoc/>
    public async Task OpenAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!Directory.Exists(Root))
            {
                _extensions = [];

                return;
            }

            await OpenListAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc/>
    public async Task<InstallResult> InstallAsync(string package, InstallOptions? options = null, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await InstallFilesAsync(package, options ?? new InstallOptions(), cancellationToken);
        }
        catch (InvalidVsixException error)
        {
            return InstallResult.Failed(error.Message);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return InstallResult.Failed($"The extension's files can't be written: {error.Message}");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc/>
    public async Task UpdateAsync(InstalledExtension extension, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            using var hold = await StoreLock.TakeAsync(Root, PatienceToChange, cancellationToken);
            await ReadListAgainAsync(cancellationToken);
            _extensions = [.. _extensions.Select(current => current.Folder == extension.Folder ? extension : current)];
            await JsonFile.WriteAsync(ListFile, _extensions, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc/>
    public async Task<ExtensionIndex?> ReadIndexAsync(InstalledExtension extension, CancellationToken cancellationToken = default)
    {
        var file = Path.Combine(FolderOf(extension), IndexName);
        var index = await JsonFile.ReadAsync<ExtensionIndex>(file, cancellationToken);
        if (index is { Format: ExtensionIndex.CurrentFormat })
        {
            return index;
        }

        // The package itself is kept beside the unpacked files for this.
        var package = PackageOf(extension);
        if (!File.Exists(package))
        {
            return null;
        }

        var made = ExtensionIndex.Of(await Task.Run(() => VsixInspector.Inspect(package), cancellationToken));
        try
        {
            await JsonFile.WriteAsync(file, made, cancellationToken);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Another window makes the same one right now. If it doesn't, the next start does.
        }

        return made;
    }

    /// <inheritdoc/>
    public string FolderOf(InstalledExtension extension) => Path.Combine(Root, extension.Folder);

    /// <inheritdoc/>
    public string PackageOf(InstalledExtension extension) => FolderOf(extension) + ".vsix";

    private async Task OpenListAsync(CancellationToken cancellationToken = default)
    {
        using var hold = await TryHoldAsync(cancellationToken);
        if (await JsonFile.ReadAsync<List<InstalledExtension>>(ListFile, cancellationToken) is not { } listed)
        {
            // A list that is there but can't be read says nothing about the folders beside it, so they all stay.
            _extensions = [];

            return;
        }

        _extensions = [.. listed.Where(extension => !extension.IsLeaving && Directory.Exists(FolderOf(extension)))];
        if (hold is null)
        {
            return;
        }

        LeftFolders.Delete(Root, [.. _extensions.Select(extension => extension.Folder)]);
        if (_extensions.Count != listed.Count)
        {
            await JsonFile.WriteAsync(ListFile, _extensions, cancellationToken);
        }
    }

    // Without it the list can be read but not cleaned up.
    private async Task<IDisposable?> TryHoldAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await StoreLock.TakeAsync(Root, PatienceToOpen, cancellationToken);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // Another window may have installed or removed something since this one read the list.
    private async Task ReadListAgainAsync(CancellationToken cancellationToken = default) =>
        _extensions = await JsonFile.ReadAsync<List<InstalledExtension>>(ListFile, cancellationToken) ?? _extensions;

    private async Task<InstallResult> InstallFilesAsync(string package, InstallOptions options, CancellationToken cancellationToken = default)
    {
        var contents = await Task.Run(() => VsixInspector.Inspect(package), cancellationToken);
        var manifest = contents.Manifest;
        using var hold = await StoreLock.TakeAsync(Root, PatienceToChange, cancellationToken);
        await ReadListAgainAsync(cancellationToken);
        var previous = _extensions.FirstOrDefault(extension => extension.Id.Equals(manifest.Id, StringComparison.OrdinalIgnoreCase));
        var extension = new InstalledExtension(manifest.Id, manifest.Version, manifest.DisplayName, manifest.Publisher, manifest.Description, NewFolderName(manifest))
        {
            Gallery = options.Gallery,
            Compatibility = options.Compatibility,
            CheckedAgainst = options.CheckedAgainst
        };

        // Unpacked under another name first, so that a stop halfway leaves nothing that looks complete.
        var folder = FolderOf(extension);
        var partial = folder + ".partial";
        await Task.Run(() => Unpack(package, partial, cancellationToken), cancellationToken);
        await JsonFile.WriteAsync(Path.Combine(partial, IndexName), ExtensionIndex.Of(contents), cancellationToken);
        Directory.Move(partial, folder);
        File.Copy(package, PackageOf(extension), overwrite: true);

        _extensions =
        [
            .. _extensions
                .Where(current => current != previous)
                .Append(extension)
                .OrderBy(current => current.Name, StringComparer.CurrentCultureIgnoreCase)
        ];
        await JsonFile.WriteAsync(ListFile, _extensions, cancellationToken);

        return new InstallResult(extension, "", previous is { IsEnabled: true });
    }

    private static void Unpack(string package, string folder, CancellationToken cancellationToken = default)
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        using var archive = VsixArchive.Open(package);
        archive.ExtractTo(folder, cancellationToken);
    }

    private string NewFolderName(VsixManifest manifest)
    {
        var plain = new string([.. $"{manifest.Id}-{manifest.Version}".Select(letter => char.IsAsciiLetterOrDigit(letter) || letter is '-' or '.' ? letter : '_')]);
        var name = plain.Length > 80 ? plain[..80] : plain;
        name = name.Trim('.');
        var number = 1;
        var folder = name;
        while (Directory.Exists(Path.Combine(Root, folder)))
        {
            number++;
            folder = $"{name}-{number}";
        }

        return folder;
    }
}
