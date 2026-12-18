namespace WpfStudio.Workspace.Testing;

/// <summary>Finds the <c>.runsettings</c> files a run setup can choose from.</summary>
public static class TestRunSetupFiles
{
    /// <summary>More than anyone picks from a list; the search stops there.</summary>
    public const int MaximumFiles = 200;

    // Build output, packages and version control hold copies or nothing of the person's own.
    private static readonly HashSet<string> Skipped = new(["bin", "obj", ".git", ".vs", "node_modules", "packages", "TestResults"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Every <c>*.runsettings</c> file under <paramref name="root"/>, sorted by path, leaving out build output, packages and version control.
    /// Folders that cannot be read are passed over. Reads the disk: call it off the UI thread.
    /// </summary>
    public static IReadOnlyList<string> FindRunSettings(string root, CancellationToken cancellationToken = default)
    {
        var found = new List<string>();
        if (!Directory.Exists(root)) return found;
        var pending = new Stack<string>([root]);
        var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false, MatchCasing = MatchCasing.CaseInsensitive, AttributesToSkip = FileAttributes.ReparsePoint };
        while (pending.Count > 0 && found.Count < MaximumFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = pending.Pop();
            try
            {
                found.AddRange(Directory.EnumerateFiles(directory, "*.runsettings", options));
                foreach (var child in Directory.EnumerateDirectories(directory, "*", options))
                    if (!Skipped.Contains(Path.GetFileName(child))) pending.Push(child);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { } // Gone or locked meanwhile.
        }
        return [.. found.Take(MaximumFiles).Order(StringComparer.OrdinalIgnoreCase)];
    }
}
