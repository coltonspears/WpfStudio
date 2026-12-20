namespace WpfStudio.Core.Projects.Publish;

/// <summary>A file in a publish folder: its path relative to the folder, its size and when it was last written (UTC).</summary>
public sealed record PublishFileInfo(string RelativePath, long Length, DateTime LastWriteUtc = default);

/// <summary>
/// What a folder holds, read once: every file below it, and whether anything in it makes deleting unsafe (a <c>.git</c>
/// folder, a link to somewhere else, more files than a publish writes). Links inside it are not followed. <see cref="IsLinked"/> is true
/// when the folder itself, or any folder above it, is a link (a junction or symbolic link): its path then does not say where
/// its files really are, so the checks on the path cannot be trusted.
/// </summary>
public sealed record PublishFolderListing(string Folder, bool Exists, IReadOnlyList<PublishFileInfo> Files, IReadOnlyList<string> Directories, bool HasGit, bool HasLinks, bool TooLarge, bool IsLinked = false)
{
    public const int Limit = 50_000;

    public static PublishFolderListing Read(string folder, int limit = Limit)
    {
        folder = PublishPaths.Trim(Path.GetFullPath(folder));
        if (!Directory.Exists(folder)) return new(folder, false, [], [], false, false, false);
        var files = new List<PublishFileInfo>();
        var directories = new List<string>();
        bool git = false, links = false, tooLarge = false;
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(folder));
        var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false, RecurseSubdirectories = false };
        while (pending.Count > 0 && !tooLarge)
        {
            foreach (var entry in pending.Pop().EnumerateFileSystemInfos("*", options))
            {
                if (entry.Name.Equals(".git", StringComparison.OrdinalIgnoreCase))
                {
                    git = true;
                    continue;
                }
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    links = true;
                    continue;
                }
                var relative = Path.GetRelativePath(folder, entry.FullName);
                if (entry is DirectoryInfo directory)
                {
                    directories.Add(relative);
                    pending.Push(directory);
                }
                else if (entry is FileInfo file) files.Add(new(relative, file.Length, file.LastWriteTimeUtc));
                if (files.Count + directories.Count > limit)
                {
                    tooLarge = true;
                    break;
                }
            }
        }
        // Read all the same, for the result card; Plan and Delete refuse a linked folder.
        return new(folder, true, files, directories, git, links, tooLarge, IsOrIsInsideLink(folder));
    }

    /// <summary>Whether the folder or a folder above it is a link; a folder whose attributes cannot be read counts as one.</summary>
    private static bool IsOrIsInsideLink(string folder)
    {
        try
        {
            for (var directory = new DirectoryInfo(folder); directory is not null; directory = directory.Parent)
                if (directory.Exists && directory.Attributes.HasFlag(FileAttributes.ReparsePoint)) return true;
            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return true;
        }
    }
}

/// <summary>
/// What "Delete existing files first" would delete, or why it must not. Decided before anything is deleted and shown to the
/// user, who confirms the list; <see cref="Files"/> is empty when there is nothing to delete.
/// </summary>
public sealed record PublishCleanupPlan(string Folder, string? Refusal, IReadOnlyList<PublishFileInfo> Files)
{
    public bool IsRefused => Refusal is not null;
    public long Bytes => Files.Sum(file => file.Length);
}

/// <summary>
/// The rules that keep "Delete existing files first" from deleting anything but an earlier publish's output. It refuses a drive
/// root, the project folder or a folder holding it, the user's profile and the system's own folders or a folder holding them,
/// a folder with a <c>.git</c> folder or a link in it, and a folder with any file an earlier publish from here did not write.
/// A pure function of its inputs, so every refusal is tested without touching a real disk.
/// </summary>
public static class PublishFolderSafety
{
    /// <param name="folder">The output folder, as a full path.</param>
    /// <param name="guarded">Folders never to delete from, nor any folder that holds them: the workspace folder, the user's profile, Windows and so on.</param>
    /// <param name="writtenByPublish">The files earlier publishes from WpfStudio wrote to this folder, relative to it.</param>
    public static PublishCleanupPlan Plan(string folder, string projectDirectory, IEnumerable<string> guarded, PublishFolderListing listing, IReadOnlyCollection<string> writtenByPublish)
    {
        folder = PublishPaths.Trim(folder);
        PublishCleanupPlan Refuse(string reason) => new(folder, reason, []);
        var root = Path.GetPathRoot(folder);
        if (string.IsNullOrEmpty(root) || PublishPaths.Same(folder, root)) return Refuse("The output folder is a drive root. Choose a folder of its own for the output.");
        if (PublishPaths.Same(folder, projectDirectory)) return Refuse("The output folder is the project folder, which holds your sources.");
        if (PublishPaths.IsInside(projectDirectory, folder)) return Refuse("The output folder holds the project folder, with your sources.");
        foreach (var place in guarded.Where(place => !string.IsNullOrWhiteSpace(place)))
            if (PublishPaths.IsInside(place, folder)) return Refuse($"The output folder is or holds {PublishPaths.Trim(place)}, which WpfStudio never deletes from.");
        if (!listing.Exists || !PublishPaths.Same(listing.Folder, folder)) return new(folder, null, []);
        if (listing.IsLinked) return Refuse("The output folder, or a folder above it, is a link to another place, so its files may not be where its path says. Nothing is deleted: choose a folder that is not reached through a link, or turn off deleting.");
        if (listing.HasGit) return Refuse("The output folder holds a .git folder: it looks like a repository, not a publish folder.");
        if (listing.HasLinks) return Refuse("The output folder holds a link to another place. Empty it yourself, or turn off deleting.");
        if (listing.TooLarge) return Refuse($"The output folder holds more than {PublishFolderListing.Limit:N0} files and folders: more than a publish writes.");
        var known = new HashSet<string>(writtenByPublish.Select(Normalize), StringComparer.OrdinalIgnoreCase);
        var unknown = listing.Files.Where(file => !known.Contains(Normalize(file.RelativePath))).ToArray();
        if (unknown.Length > 0)
        {
            var names = string.Join(", ", unknown.Take(3).Select(file => file.RelativePath)) + (unknown.Length > 3 ? $" and {unknown.Length - 3:N0} more" : "");
            return Refuse($"The output folder holds {(unknown.Length == 1 ? "a file" : $"{unknown.Length:N0} files")} an earlier publish from WpfStudio did not write ({names}). " +
                "Nothing is deleted: empty the folder yourself, choose another folder, or turn off deleting.");
        }
        return new(folder, null, listing.Files);
    }

    private static string Normalize(string relative) => relative.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);

    /// <summary>The user's profile and the system's folders, on this machine, for <see cref="Plan"/>.</summary>
    public static IReadOnlyList<string> SystemFolders() =>
    [
        .. new[]
        {
            Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.Windows,
            Environment.SpecialFolder.System, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.CommonApplicationData,
        }.Select(Environment.GetFolderPath).Where(path => path.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase),
    ];

    /// <summary>
    /// Deletes exactly the confirmed files, then the folders left empty, never the output folder itself. The folder is read again
    /// first and nothing is deleted when it no longer holds exactly the files that were confirmed.
    /// </summary>
    public static int Delete(PublishCleanupPlan plan, PublishFolderListing current)
    {
        if (plan.IsRefused) throw new InvalidOperationException(plan.Refusal);
        if (plan.Files.Count == 0) return 0;
        var confirmed = plan.Files.Select(file => (Normalize(file.RelativePath).ToUpperInvariant(), file.Length)).ToHashSet();
        var now = current.Files.Select(file => (Normalize(file.RelativePath).ToUpperInvariant(), file.Length)).ToHashSet();
        if (!PublishPaths.Same(current.Folder, plan.Folder) || current.HasGit || current.HasLinks || current.IsLinked || current.TooLarge || !confirmed.SetEquals(now))
            throw new InvalidOperationException("The output folder changed after its files were listed, so nothing was deleted. Publish again to see the new list.");
        var deleted = 0;
        foreach (var file in plan.Files)
        {
            var path = Path.GetFullPath(Path.Combine(plan.Folder, Normalize(file.RelativePath)));
            if (!PublishPaths.IsInside(path, plan.Folder) || PublishPaths.Same(path, plan.Folder)) continue;
            File.Delete(path);
            deleted++;
        }
        // Deepest first, so a folder is empty by the time it is reached; one that still holds something stays.
        foreach (var directory in current.Directories.OrderByDescending(path => path.Length))
        {
            var path = Path.GetFullPath(Path.Combine(plan.Folder, directory));
            if (!PublishPaths.IsInside(path, plan.Folder) || PublishPaths.Same(path, plan.Folder)) continue;
            try
            {
                if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
            }
            catch (IOException) { } // Something was added meanwhile; it stays.
        }
        return deleted;
    }
}
