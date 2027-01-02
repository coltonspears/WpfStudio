namespace WpfStudio.Extensions.Packages;

/// <summary>
/// Paths as packages write them.
/// </summary>
internal static class PartPath
{
    /// <summary>
    /// The path with forward slashes and without a leading one.
    /// </summary>
    /// <exception cref="InvalidVsixException">The path is absolute or leaves the package.</exception>
    public static string Normalize(string path)
    {
        var parts = path
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(part => part != ".")
            .ToList();
        if (parts.Count == 0 || parts.Any(IsUnsafe))
        {
            throw new InvalidVsixException($"The package names an unusable path: \"{path}\".");
        }

        return string.Join('/', parts);
    }

    /// <summary>
    /// Whether the path belongs to the package format and not to the extension.
    /// </summary>
    public static bool IsPackaging(string path) =>
        path.Equals("[Content_Types].xml", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("_rels/", StringComparison.OrdinalIgnoreCase)
        || path.Contains("/_rels/", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("package/services/", StringComparison.OrdinalIgnoreCase);

    // A trailing dot or space is dropped by Windows, so "..  " or "a." would name something else than it says.
    private static bool IsUnsafe(string part) =>
        part == ".."
        || part.EndsWith('.')
        || part.EndsWith(' ')
        || part.AsSpan().ContainsAny(":*?\"<>|")
        || part.Any(char.IsControl);
}
