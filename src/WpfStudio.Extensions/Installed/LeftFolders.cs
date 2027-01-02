namespace WpfStudio.Extensions.Installed;

/// <summary>
/// Deletes the folders of extensions that were removed or replaced.
/// </summary>
internal static class LeftFolders
{
    private const string Mark = ".left";

    /// <summary>
    /// Deletes every folder that isn't needed any more. One that a window still uses stays for the next start.
    /// </summary>
    /// <param name="root">The folder of all extensions.</param>
    /// <param name="kept">The names of the folders to keep.</param>
    public static void Delete(string root, IReadOnlyList<string> kept)
    {
        foreach (var folder in Directory.GetDirectories(root).Where(folder => !kept.Contains(Path.GetFileName(folder), StringComparer.OrdinalIgnoreCase)))
        {
            try
            {
                Directory.Delete(SetAside(folder), recursive: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Another window still uses it. The next start tries again.
            }
        }
    }

    // Windows refuses a new name while a file in the folder is in use. Deleting at once would take the files that aren't away from
    // the window that runs the extension.
    private static string SetAside(string folder)
    {
        if (folder.EndsWith(Mark, StringComparison.Ordinal))
        {
            return folder;
        }

        var left = folder + Mark;
        Directory.Move(folder, left);
        File.Delete(folder + ".vsix");

        return left;
    }
}
