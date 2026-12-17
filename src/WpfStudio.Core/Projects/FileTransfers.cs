namespace WpfStudio.Core.Projects;

/// <summary>
/// Carries out a <see cref="FileMovePlan"/> on the disk. Every source and destination is checked against the workspace
/// first, nothing is ever written over, and when one step fails the steps before it are undone, so a failed move does
/// not leave half a view in one folder and half in another.
/// </summary>
public static class FileTransfers
{
    /// <summary>
    /// Moves, or with <paramref name="copy"/> copies, what the plan says. Throws with the reason when the plan was refused,
    /// still has clashes, or would write or remove a path outside <paramref name="boundary"/>; then nothing has been touched.
    /// </summary>
    /// <returns>The moves made, in order.</returns>
    public static IReadOnlyList<FileMove> Apply(FileMovePlan plan, bool copy, WorkspaceBoundary boundary)
    {
        if (plan.Problem is { } problem) throw new InvalidOperationException(problem);
        if (plan.Clashes.Count > 0) throw new IOException($"{Path.GetFileName(plan.Clashes[0].Destination)} already exists. Nothing was {(copy ? "copied" : "moved")}.");
        foreach (var move in plan.Moves)
        {
            // A copy may read from anywhere, as Add existing file does; only what it writes must lie in the workspace.
            if (!copy) boundary.Require(move.Source);
            boundary.Require(move.Destination);
            if (!copy && boundary.IsRoot(move.Source)) throw new InvalidOperationException($"{Path.GetFileName(move.Source)} is a project or solution folder. Rename or move it outside WpfStudio.");
        }
        var done = new List<FileMove>();
        try
        {
            foreach (var move in plan.Moves)
            {
                var destinationParent = Path.GetDirectoryName(move.Destination)!;
                if (!Directory.Exists(destinationParent)) throw new DirectoryNotFoundException($"The folder {destinationParent} no longer exists.");
                if (copy) Copy(move);
                else Move(move);
                done.Add(move);
            }
        }
        catch
        {
            Undo(done, copy);
            throw;
        }
        return done;
    }

    private static void Move(FileMove move)
    {
        var caseOnly = move.Source.Equals(move.Destination, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && (File.Exists(move.Destination) || Directory.Exists(move.Destination)))
            throw new IOException($"{Path.GetFileName(move.Destination)} already exists. Nothing was replaced.");
        if (!move.IsDirectory) { File.Move(move.Source, move.Destination, overwrite: false); return; }
        if (!caseOnly) { Directory.Move(move.Source, move.Destination); return; }
        // A folder whose name only changes case is renamed through a free name, which every file system accepts.
        var step = move.Source + "." + Guid.NewGuid().ToString("N")[..8];
        Directory.Move(move.Source, step);
        Directory.Move(step, move.Destination);
    }

    private static void Copy(FileMove move)
    {
        if (File.Exists(move.Destination) || Directory.Exists(move.Destination)) throw new IOException($"{Path.GetFileName(move.Destination)} already exists. Nothing was replaced.");
        if (!move.IsDirectory) { File.Copy(move.Source, move.Destination, overwrite: false); return; }
        Directory.CreateDirectory(move.Destination);
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(move.Source, "*", SearchOption.TopDirectoryOnly))
            {
                // Build output and tool folders are not part of what the user copies.
                if (ItemNames.IsProtectedFolder(Path.GetFileName(directory))) continue;
                Copy(new FileMove(directory, Path.Combine(move.Destination, Path.GetFileName(directory)), true));
            }
            foreach (var file in Directory.EnumerateFiles(move.Source))
                File.Copy(file, Path.Combine(move.Destination, Path.GetFileName(file)), overwrite: false);
        }
        catch
        {
            // The folder was made by this copy, so a copy that fails part way removes it with what it holds so far.
            try { Directory.Delete(move.Destination, recursive: true); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>Puts back what a failed transfer had done so far: moves go back, copies made by it are removed.</summary>
    private static void Undo(List<FileMove> done, bool copy)
    {
        for (var index = done.Count - 1; index >= 0; index--)
        {
            var move = done[index];
            try
            {
                if (!copy) Move(new FileMove(move.Destination, move.Source, move.IsDirectory));
                else if (move.IsDirectory) Directory.Delete(move.Destination, recursive: true);
                else File.Delete(move.Destination);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Creates an empty folder. Throws when the name is taken or the place lies outside the workspace.</summary>
    public static void CreateFolder(string path, WorkspaceBoundary boundary)
    {
        boundary.Require(path);
        if (File.Exists(path) || Directory.Exists(path)) throw new IOException($"{Path.GetFileName(path)} already exists in this folder.");
        Directory.CreateDirectory(path);
    }

    /// <summary>Writes a new file. Throws when the name is taken or the place lies outside the workspace; an existing file is never replaced.</summary>
    public static void CreateFile(string path, string text, WorkspaceBoundary boundary)
    {
        boundary.Require(path);
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(text);
    }
}
