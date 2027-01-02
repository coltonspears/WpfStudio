namespace WpfStudio.Extensions.Host.Packages;

/// <summary>
/// The packages of all extensions.
/// </summary>
public interface IPackageTable
{
    /// <summary>
    /// Every package, whether it has started or not.
    /// </summary>
    IReadOnlyCollection<RunningPackage> All { get; }

    /// <summary>
    /// Adds the packages of an extension.
    /// </summary>
    /// <param name="packages">The packages.</param>
    void Add(IEnumerable<RunningPackage> packages);

    /// <summary>
    /// Finds a package.
    /// </summary>
    /// <param name="id">The package's id.</param>
    /// <returns>The package, or null.</returns>
    RunningPackage? Find(Guid id);
}
