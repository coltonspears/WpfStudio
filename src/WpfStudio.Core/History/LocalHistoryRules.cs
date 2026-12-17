namespace WpfStudio.Core.History;

/// <summary>
/// Which files never get a local history. History is a second copy of source text outside the repository, so files
/// that usually hold secrets are left out, as are build output and other tools' own folders.
/// </summary>
public static class LocalHistoryRules
{
    private static readonly HashSet<string> ExcludedFolders = new(StringComparer.OrdinalIgnoreCase) { ".git", "bin", "obj", ".vs", "node_modules" };
    private static readonly HashSet<string> ExcludedExtensions = new(StringComparer.OrdinalIgnoreCase) { ".pfx", ".p12", ".snk", ".key", ".pem", ".user" };

    /// <summary>The rules as shown to the user, where the overlay says what is not kept.</summary>
    public const string Summary = "Not kept: *.pfx, *.p12, *.snk, *.key, *.pem, .env*, secrets.json, *.user, files over 2 MB, binary files, and anything under .git, bin, obj, .vs or node_modules.";

    /// <summary>True for a workspace-relative path whose versions must not be kept.</summary>
    public static bool IsExcluded(string relativePath)
    {
        var segments = relativePath.Split('/', '\\');
        for (var i = 0; i < segments.Length - 1; i++)
            if (ExcludedFolders.Contains(segments[i])) return true;
        var name = segments[^1];
        return name.Length == 0 || name.StartsWith(".env", StringComparison.OrdinalIgnoreCase) || name.Equals("secrets.json", StringComparison.OrdinalIgnoreCase)
            || ExcludedExtensions.Contains(Path.GetExtension(name));
    }
}
