namespace WpfStudio.Core.Projects.Publish;

/// <summary>
/// The files in a publish folder after a publish, split into those the publish wrote (<see cref="Written"/>) and the rest
/// (<see cref="Others"/>). Only <see cref="Written"/> is recorded, so only those files can be deleted by a later
/// "Delete existing files first". <see cref="Known"/> is false when the folder could not be read before the publish: then
/// nothing new is counted as written.
/// </summary>
public sealed record PublishOutput(IReadOnlyList<PublishFileInfo> Written, IReadOnlyList<PublishFileInfo> Others, bool Known);

/// <summary>Decides which files in a publish folder a publish wrote, from the folder as read just before and just after it.</summary>
public static class PublishOwnership
{
    /// <param name="before">The folder read inside the operation, just before the publish started; null when it could not be read.</param>
    /// <param name="after">The folder read after the publish succeeded.</param>
    /// <param name="earlierOwned">The files earlier publishes from WpfStudio wrote to this folder, relative to it.</param>
    /// <remarks>
    /// A file counts as written when it was not there before, or its size or last write time changed. A file an earlier publish
    /// wrote that is still there stays written: an incremental publish skips files that did not change. Any other file, such as
    /// a database the user keeps next to the program, is never counted, whatever its name.
    /// </remarks>
    public static PublishOutput Of(PublishFolderListing? before, PublishFolderListing after, IReadOnlyCollection<string> earlierOwned)
    {
        var known = before is { TooLarge: false } && !after.TooLarge;
        var owned = new HashSet<string>(earlierOwned.Select(Key), StringComparer.OrdinalIgnoreCase);
        var previous = new Dictionary<string, PublishFileInfo>(StringComparer.OrdinalIgnoreCase);
        if (known && before!.Exists)
            foreach (var file in before.Files) previous[Key(file.RelativePath)] = file;
        var written = new List<PublishFileInfo>();
        var others = new List<PublishFileInfo>();
        foreach (var file in after.Files)
        {
            var key = Key(file.RelativePath);
            var isNew = known && (!previous.TryGetValue(key, out var was) || was.Length != file.Length || was.LastWriteUtc != file.LastWriteUtc);
            (isNew || owned.Contains(key) ? written : others).Add(file);
        }
        return new(written, others, known);
    }

    private static string Key(string relative) => relative.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
}
