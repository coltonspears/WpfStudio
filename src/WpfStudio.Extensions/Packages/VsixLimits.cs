namespace WpfStudio.Extensions.Packages;

/// <summary>
/// How large a package may be. They keep a damaged or hostile file from filling the memory or the disk.
/// </summary>
public sealed record VsixLimits
{
    /// <summary>
    /// The limits used when none are given. They are far above what real extensions need.
    /// </summary>
    public static VsixLimits Default { get; } = new();

    /// <summary>
    /// The most files a package may hold.
    /// </summary>
    public int MaxFiles { get; init; } = 20_000;

    /// <summary>
    /// The most bytes all files may have together once unpacked.
    /// </summary>
    public long MaxTotalBytes { get; init; } = 2L * 1024 * 1024 * 1024;

    /// <summary>
    /// The most bytes one file may have when it is read into memory.
    /// </summary>
    public int MaxFileBytes { get; init; } = 256 * 1024 * 1024;
}
