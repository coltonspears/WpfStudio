namespace WpfStudio.LanguageServers.Texts;

/// <summary>
/// Turns paths into the addresses of the protocol and back.
/// </summary>
internal static class FileUri
{
    /// <summary>
    /// The address of a file.
    /// </summary>
    /// <param name="path">Its full path.</param>
    public static string Of(string path) => new Uri(path).AbsoluteUri;

    /// <summary>
    /// The path in an address.
    /// </summary>
    /// <param name="uri">The address.</param>
    /// <returns>The path. Null when it isn't one of a file.</returns>
    public static string? PathOf(string? uri)
    {
        // Many servers write the colon after the drive as %3A, as VS Code does, and .NET doesn't see a drive in that.
        if (!Uri.TryCreate(uri?.Replace("%3A", ":", StringComparison.OrdinalIgnoreCase), UriKind.Absolute, out var address) || !address.IsFile)
        {
            return null;
        }

        return Path.GetFullPath(address.LocalPath);
    }
}
