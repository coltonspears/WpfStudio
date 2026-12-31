namespace WpfStudio.Core.Projects;

/// <summary>What a plan may ask of the disk. Tests answer from a list instead.</summary>
public sealed class FileProbe(Func<string, bool> fileExists, Func<string, bool> directoryExists, Func<string, IEnumerable<string>> filesIn, Func<string, int>? countFiles = null)
{
    public static FileProbe Disk { get; } = new(File.Exists, Directory.Exists, directory => Directory.Exists(directory) ? Directory.EnumerateFiles(directory) : [],
        directory => Directory.Exists(directory) ? Directory.EnumerateFiles(directory, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 }).Count() : 0);

    /// <summary>A probe that knows exactly these files and folders, and the folders the files are in.</summary>
    public static FileProbe Of(IEnumerable<string> files, IEnumerable<string>? directories = null)
    {
        var known = files.Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var folders = (directories ?? []).Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in known)
            for (var parent = Path.GetDirectoryName(file); parent is { Length: > 0 } && folders.Add(parent); parent = Path.GetDirectoryName(parent)) { }
        return new(path => known.Contains(Path.GetFullPath(path)), path => folders.Contains(Path.GetFullPath(path)),
            directory => known.Where(file => string.Equals(Path.GetDirectoryName(file), Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase)),
            directory => known.Count(file => FileMoves.IsUnder(file, Path.GetFullPath(directory))));
    }

    public bool FileExists(string path) => fileExists(path);
    public bool DirectoryExists(string path) => directoryExists(path);
    public bool Exists(string path) => fileExists(path) || directoryExists(path);
    public IEnumerable<string> FilesIn(string directory) => filesIn(directory);
    /// <summary>How many files a folder holds, at any depth.</summary>
    public int CountFiles(string directory) => countFiles?.Invoke(directory) ?? filesIn(directory).Count();
}

/// <summary>One file or folder going from one path to another.</summary>
public sealed record FileMove(string Source, string Destination, bool IsDirectory);

/// <summary>
/// What a rename, move, copy or duplicate would do, worked out before anything is touched. <see cref="Problem"/> says why
/// nothing can be done; <see cref="Clashes"/> are destinations that exist already and must be asked about.
/// </summary>
public sealed record FileMovePlan(IReadOnlyList<FileMove> Moves, IReadOnlyList<FileMove> Clashes, string? Problem = null)
{
    public static FileMovePlan Refused(string problem) => new([], [], problem);
}

/// <summary>
/// What a delete takes: the selected files and folders, the files that belong to them (<c>X.xaml.cs</c> with
/// <c>X.xaml</c>), how many files that is in all, and the question that names it before anything goes.
/// </summary>
public sealed record DeletionPlan(IReadOnlyList<string> Paths, int FileCount, string Question, string? Problem = null);

/// <summary>
/// Plans the file commands of Solution Explorer as pure functions of the paths and what exists. A file takes the files
/// generated for it along: <c>MainWindow.xaml.cs</c> with <c>MainWindow.xaml</c>, <c>Resources.Designer.cs</c> with
/// <c>Resources.resx</c>. Partial-class files such as <c>Shell.Tools.cs</c> are source of their own and stay.
/// </summary>
public static class FileMoves
{
    private static readonly string[] CodeExtensions = [".cs", ".vb"];
    private static readonly string[] DesignerOwners = [".resx", ".settings"];

    /// <summary>The files beside <paramref name="file"/> that belong to it and follow it when it is renamed, moved, copied or deleted.</summary>
    public static IReadOnlyList<string> Companions(string file, FileProbe disk)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(file))!;
        var name = Path.GetFileName(file);
        return disk.FilesIn(directory).Where(sibling => CompanionSuffix(name, Path.GetFileName(sibling)) is not null)
            .OrderBy(sibling => sibling, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static bool IsCompanion(string owner, string candidate) => string.Equals(Path.GetDirectoryName(owner), Path.GetDirectoryName(candidate), StringComparison.OrdinalIgnoreCase)
        && CompanionSuffix(Path.GetFileName(owner), Path.GetFileName(candidate)) is not null;

    /// <summary>What a companion's name adds to its owner's stem (<c>.xaml.cs</c>, <c>.Designer.cs</c>); null when the file is no companion of the owner.</summary>
    private static string? CompanionSuffix(string ownerName, string candidateName)
    {
        var ownerExtension = Path.GetExtension(ownerName);
        var stem = Path.GetFileNameWithoutExtension(ownerName);
        if (ownerExtension.Length == 0 || CodeExtensions.Contains(ownerExtension, StringComparer.OrdinalIgnoreCase)) return null;
        foreach (var code in CodeExtensions)
        {
            if (candidateName.Equals(ownerName + code, StringComparison.OrdinalIgnoreCase)) return candidateName[stem.Length..];
            if (DesignerOwners.Contains(ownerExtension, StringComparer.OrdinalIgnoreCase) && candidateName.Equals(stem + ".Designer" + code, StringComparison.OrdinalIgnoreCase))
                return candidateName[stem.Length..];
        }
        return null;
    }

    /// <summary>The name a companion takes when its owner is renamed: <c>CustomerView.xaml.cs</c> becomes <c>ClientView.xaml.cs</c>.</summary>
    private static string CompanionName(string ownerName, string companionName, string newOwnerName) =>
        Path.GetFileNameWithoutExtension(newOwnerName) + CompanionSuffix(ownerName, companionName);

    /// <summary>Renames a file or folder in place. A name that is taken is a problem, never a replacement.</summary>
    public static FileMovePlan Rename(string path, string newName, bool isDirectory, FileProbe disk)
    {
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if ((isDirectory ? ItemNames.FolderNameProblem(newName) : ItemNames.FileNameProblem(newName)) is { } invalid) return FileMovePlan.Refused(invalid);
        var oldName = Path.GetFileName(path);
        if (oldName == newName) return FileMovePlan.Refused("The name is unchanged.");
        var directory = Path.GetDirectoryName(path)!;
        var moves = new List<FileMove> { new(path, Path.Combine(directory, newName), isDirectory) };
        if (!isDirectory)
        {
            // A companion keeps its role only while the owner keeps its extension: Page.xaml renamed to Page.txt leaves Page.xaml.cs alone.
            var sameKind = Path.GetExtension(oldName).Equals(Path.GetExtension(newName), StringComparison.OrdinalIgnoreCase);
            if (sameKind) moves.AddRange(Companions(path, disk).Select(companion => new FileMove(companion, Path.Combine(directory, CompanionName(oldName, Path.GetFileName(companion), newName)), false)));
        }
        // On Windows Customer.cs and customer.cs are one file, so a change of case alone finds "itself" and is no clash.
        var taken = moves.FirstOrDefault(move => disk.Exists(move.Destination) && !moves.Any(other => other.Source.Equals(move.Destination, StringComparison.OrdinalIgnoreCase)));
        return taken is null ? new(moves, []) : FileMovePlan.Refused($"{Path.GetFileName(taken.Destination)} already exists in this folder. Choose another name.");
    }

    /// <summary>
    /// Moves or copies files and folders into <paramref name="destinationDirectory"/>. A copy into the folder the source
    /// is in becomes a duplicate with a new name; a move there is nothing to do. Folders are never merged. With
    /// <paramref name="keepBoth"/> an item whose name is taken there arrives under a copy's name instead of clashing.
    /// </summary>
    public static FileMovePlan Transfer(IEnumerable<string> sources, string destinationDirectory, bool copy, FileProbe disk, bool keepBoth = false)
    {
        destinationDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destinationDirectory));
        var named = sources.Select(source => Path.TrimEndingDirectorySeparator(Path.GetFullPath(source))).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        // What lies inside a folder that is going anyway goes with the folder, and a code-behind with its window, under its name.
        var requested = named.Where(source => !named.Any(other => disk.DirectoryExists(other) ? IsUnder(source, other) : IsCompanion(other, source))).ToArray();
        var moves = new List<FileMove>();
        foreach (var source in requested)
        {
            var isDirectory = disk.DirectoryExists(source);
            if (!isDirectory && !disk.FileExists(source)) return FileMovePlan.Refused($"{Path.GetFileName(source)} no longer exists.");
            if (isDirectory && (destinationDirectory.Equals(source, StringComparison.OrdinalIgnoreCase) || IsUnder(destinationDirectory, source)))
                return FileMovePlan.Refused($"{Path.GetFileName(source)} cannot be {(copy ? "copied" : "moved")} into itself.");
            var here = string.Equals(Path.GetDirectoryName(source), destinationDirectory, StringComparison.OrdinalIgnoreCase);
            if (here && !copy) continue;
            var group = isDirectory ? [] : Companions(source, disk);
            if (here)
            {
                moves.AddRange(DuplicateMoves(source, isDirectory, group, disk, moves, destinationDirectory));
                continue;
            }
            List<FileMove> arriving = [new(source, Path.Combine(destinationDirectory, Path.GetFileName(source)), isDirectory),
                .. group.Select(companion => new FileMove(companion, Path.Combine(destinationDirectory, Path.GetFileName(companion)), false))];
            var taken = arriving.Any(move => disk.Exists(move.Destination) || moves.Any(other => other.Destination.Equals(move.Destination, StringComparison.OrdinalIgnoreCase)));
            moves.AddRange(keepBoth && taken ? DuplicateMoves(source, isDirectory, group, disk, moves, destinationDirectory) : arriving);
        }
        moves = moves.DistinctBy(move => move.Source, StringComparer.OrdinalIgnoreCase).ToList();
        if (moves.Count == 0) return FileMovePlan.Refused(requested.Length == 1 ? $"{Path.GetFileName(requested[0])} is already in this folder." : "These files are already in this folder.");
        if (moves.GroupBy(move => move.Destination, StringComparer.OrdinalIgnoreCase).FirstOrDefault(sameName => sameName.Count() > 1) is { } twice)
            return FileMovePlan.Refused($"Two of the selected items are named {Path.GetFileName(twice.Key)}. {(copy ? "Copy" : "Move")} them one at a time.");
        var clashes = moves.Where(move => disk.Exists(move.Destination)).ToArray();
        if (clashes.FirstOrDefault(clash => clash.IsDirectory || disk.DirectoryExists(clash.Destination)) is { } folder)
            return FileMovePlan.Refused($"A folder named {Path.GetFileName(folder.Destination)} already exists there. Folders are not merged: rename one of them first.");
        return new(moves, clashes);
    }

    /// <summary>A copy beside the original, named as Windows names one: <c>Customer - Copy.cs</c>, then <c>Customer - Copy (2).cs</c>.</summary>
    public static FileMovePlan Duplicate(string path, FileProbe disk)
    {
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var isDirectory = disk.DirectoryExists(path);
        if (!isDirectory && !disk.FileExists(path)) return FileMovePlan.Refused($"{Path.GetFileName(path)} no longer exists.");
        return new(DuplicateMoves(path, isDirectory, isDirectory ? [] : Companions(path, disk), disk, [], Path.GetDirectoryName(path)!), []);
    }

    /// <summary>The source and its companions copied into <paramref name="directory"/> under the first copy's name free there.</summary>
    private static List<FileMove> DuplicateMoves(string source, bool isDirectory, IReadOnlyList<string> companions, FileProbe disk, IReadOnlyCollection<FileMove> planned, string directory)
    {
        var name = Path.GetFileName(source);
        for (var ordinal = 1; ; ordinal++)
        {
            var copyName = CopyName(name, ordinal, isDirectory);
            var moves = new List<FileMove> { new(source, Path.Combine(directory, copyName), isDirectory) };
            moves.AddRange(companions.Select(companion => new FileMove(companion, Path.Combine(directory, CompanionName(name, Path.GetFileName(companion), copyName)), false)));
            if (!moves.Any(move => disk.Exists(move.Destination) || planned.Any(other => other.Destination.Equals(move.Destination, StringComparison.OrdinalIgnoreCase)))) return moves;
        }
    }

    /// <summary>The name of the <paramref name="ordinal"/>th copy: the text goes before the extension of a file and at the end of a folder's name.</summary>
    public static string CopyName(string name, int ordinal, bool isDirectory = false)
    {
        var suffix = ordinal <= 1 ? " - Copy" : $" - Copy ({ordinal})";
        return isDirectory ? name + suffix : Path.GetFileNameWithoutExtension(name) + suffix + Path.GetExtension(name);
    }

    /// <summary>
    /// The files and folders a delete of <paramref name="paths"/> takes, with their companions, and the question to ask
    /// first. Something inside a folder that goes anyway is not counted twice.
    /// </summary>
    public static DeletionPlan Deletion(IEnumerable<string> paths, FileProbe disk)
    {
        var named = paths.Select(path => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var top = named.Where(path => !named.Any(other => disk.DirectoryExists(other) && IsUnder(path, other))).ToList();
        if (top.Count == 0) return new([], 0, "", "Select a file or folder to delete.");
        if (top.FirstOrDefault(path => !disk.Exists(path)) is { } gone) return new([], 0, "", $"{Path.GetFileName(gone)} no longer exists.");
        foreach (var file in top.Where(disk.FileExists).ToArray())
            foreach (var companion in Companions(file, disk))
                if (!top.Contains(companion, StringComparer.OrdinalIgnoreCase)) top.Add(companion);
        var folders = top.Where(disk.DirectoryExists).ToArray();
        var fileCount = top.Count - folders.Length + folders.Sum(disk.CountFiles);
        static string Files(int count) => count == 1 ? "1 file" : $"{count} files";
        string question;
        if (top.Count == 1 && folders.Length == 1)
            question = fileCount == 0 ? $"Delete the empty folder {Path.GetFileName(folders[0])}?" : $"Delete the folder {Path.GetFileName(folders[0])} and the {Files(fileCount)} in it?";
        else if (folders.Length == 0 && top.Count <= 3)
            question = $"Delete {JoinNames(top.Select(path => Path.GetFileName(path)).ToArray())}?";
        else
        {
            var names = top.Take(5).Select(path => Path.GetFileName(path)).ToList();
            if (top.Count > 5) names.Add($"{top.Count - 5} more");
            question = $"Delete these {top.Count} items ({Files(fileCount)} in all)? {string.Join(", ", names)}.";
        }
        return new(top, fileCount, question);
    }

    private static string JoinNames(IReadOnlyList<string> names) => names.Count switch
    {
        1 => names[0],
        2 => $"{names[0]} and {names[1]}",
        _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1]
    };

    /// <summary>True when <paramref name="path"/> lies inside <paramref name="folder"/>, at any depth.</summary>
    public static bool IsUnder(string path, string folder) =>
        path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>Where a path ends up after <paramref name="moves"/>: itself moved, or carried along inside a moved folder. Null when it stays.</summary>
    public static string? Follow(string path, IEnumerable<FileMove> moves)
    {
        foreach (var move in moves)
        {
            if (path.Equals(move.Source, StringComparison.OrdinalIgnoreCase)) return move.Destination;
            if (move.IsDirectory && IsUnder(path, move.Source)) return Path.Combine(move.Destination, Path.GetRelativePath(move.Source, path));
        }
        return null;
    }
}
