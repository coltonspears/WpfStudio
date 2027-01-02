namespace WpfStudio.Extensions.Packages;

/// <summary>
/// A file inside a package.
/// </summary>
/// <param name="Path">Its path in the package, with forward slashes and without the escapes the package format uses.</param>
/// <param name="Length">Its size once unpacked.</param>
public sealed record VsixFile(string Path, long Length)
{
    /// <summary>
    /// The file's name without its folders.
    /// </summary>
    public string Name => Path.Split('/').Last();

    /// <summary>
    /// Whether the file's name ends in this extension, such as <c>.dll</c>.
    /// </summary>
    public bool HasExtension(string extension) => Path.EndsWith(extension, StringComparison.OrdinalIgnoreCase);
}
