using System.IO.Compression;

namespace WpfStudio.Extensions.Packages;

/// <summary>
/// A <c>.vsix</c> file, which is a ZIP with the names of the Open Packaging Conventions. Every path is checked before it is
/// used, so that no entry can name a place outside the folder it is unpacked to.
/// </summary>
public sealed class VsixArchive : IDisposable
{
    private readonly ZipArchive _zip;
    private readonly VsixLimits _limits;
    private readonly Dictionary<string, ZipArchiveEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

    private VsixArchive(ZipArchive zip, VsixLimits limits)
    {
        _zip = zip;
        _limits = limits;
    }

    /// <summary>
    /// The files of the package, without the parts that only describe the ZIP itself.
    /// </summary>
    public IReadOnlyList<VsixFile> Files { get; private set; } = [];

    /// <summary>
    /// Whether the package carries a digital signature. It says nothing about whether the signature is valid.
    /// </summary>
    public bool IsSigned { get; private set; }

    /// <summary>
    /// Opens a package file.
    /// </summary>
    /// <exception cref="InvalidVsixException">The file is not a package, or goes over a limit.</exception>
    public static VsixArchive Open(string path, VsixLimits? limits = null) => Open(File.OpenRead(path), limits);

    /// <summary>
    /// Opens a package from a stream, which the archive then owns.
    /// </summary>
    /// <exception cref="InvalidVsixException">The stream is not a package, or goes over a limit.</exception>
    public static VsixArchive Open(Stream stream, VsixLimits? limits = null)
    {
        ZipArchive? zip = null;
        try
        {
            zip = new ZipArchive(stream, ZipArchiveMode.Read);
            var archive = new VsixArchive(zip, limits ?? VsixLimits.Default);
            archive.Index();

            return archive;
        }
        catch (InvalidDataException error)
        {
            zip?.Dispose();
            stream.Dispose();

            throw new InvalidVsixException("The file is not a VSIX package: it isn't a readable ZIP file.", error);
        }
        catch (InvalidVsixException)
        {
            zip?.Dispose();
            stream.Dispose();

            throw;
        }
    }

    /// <summary>
    /// Whether the package has this file. Case doesn't matter.
    /// </summary>
    public bool Contains(string path) => _entries.ContainsKey(PartPath.Normalize(path));

    /// <summary>
    /// The content of a file.
    /// </summary>
    /// <exception cref="InvalidVsixException">The file is missing or too large.</exception>
    public byte[] Read(string path)
    {
        if (!_entries.TryGetValue(PartPath.Normalize(path), out var entry))
        {
            throw new InvalidVsixException($"The package has no file \"{path}\".");
        }

        if (entry.Length > _limits.MaxFileBytes)
        {
            throw new InvalidVsixException($"\"{path}\" is too large to read.");
        }

        using var stream = entry.Open();
        using var content = new MemoryStream((int)entry.Length);
        CopyAtMost(stream, content, entry.Length, path);

        return content.ToArray();
    }

    /// <summary>
    /// Writes the package's files below a folder.
    /// </summary>
    /// <exception cref="InvalidVsixException">A file is larger than the package says.</exception>
    public void ExtractTo(string folder, CancellationToken cancellationToken = default)
    {
        var root = Path.GetFullPath(folder);
        Directory.CreateDirectory(root);
        foreach (var file in Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var target = Path.GetFullPath(Path.Combine(root, file.Path));
            if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidVsixException($"\"{file.Path}\" points outside the package.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target) ?? root);
            using var source = _entries[file.Path].Open();
            using var destination = File.Create(target);
            CopyAtMost(source, destination, file.Length, file.Path);
        }
    }

    /// <inheritdoc/>
    public void Dispose() => _zip.Dispose();

    private static void CopyAtMost(Stream source, Stream destination, long length, string path)
    {
        var buffer = new byte[81920];
        var left = length;
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            left -= read;
            if (left < 0)
            {
                throw new InvalidVsixException($"\"{path}\" is larger than the package says it is.");
            }

            destination.Write(buffer, 0, read);
        }
    }

    private void Index()
    {
        if (_zip.Entries.Count > _limits.MaxFiles)
        {
            throw new InvalidVsixException($"The package holds {_zip.Entries.Count:N0} files. At most {_limits.MaxFiles:N0} are allowed.");
        }

        var files = new List<VsixFile>();
        var total = 0L;
        foreach (var entry in _zip.Entries)
        {
            if (entry.FullName.EndsWith('/'))
            {
                continue;
            }

            var path = PartPath.Normalize(Uri.UnescapeDataString(entry.FullName));
            total += entry.Length;
            if (total > _limits.MaxTotalBytes)
            {
                throw new InvalidVsixException("The package is too large once unpacked.");
            }

            if (PartPath.IsPackaging(path))
            {
                IsSigned |= path.StartsWith("package/services/digital-signature/", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (_entries.TryAdd(path, entry))
            {
                files.Add(new VsixFile(path, entry.Length));
            }
        }

        Files = files;
    }
}
