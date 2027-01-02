using System.Collections.Concurrent;

namespace WpfStudio.Extensions.Host.Packages;

/// <summary>
/// The packages of all extensions.
/// </summary>
public sealed class PackageTable : IPackageTable
{
    private readonly ConcurrentDictionary<Guid, RunningPackage> _packages = new();

    /// <inheritdoc/>
    public IReadOnlyCollection<RunningPackage> All => [.. _packages.Values];

    /// <inheritdoc/>
    public void Add(IEnumerable<RunningPackage> packages)
    {
        ArgumentNullException.ThrowIfNull(packages);
        foreach (var package in packages)
        {
            _packages[package.Id] = package;
        }
    }

    /// <inheritdoc/>
    public RunningPackage? Find(Guid id) => _packages.GetValueOrDefault(id);
}
