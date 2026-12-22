namespace WpfStudio.Core;

/// <summary>
/// The folders listed under Settings › Symbol directories, as saved in settings.json. They are searched, in this order,
/// for assemblies that a project's build output and its references do not provide. The XAML designer searches them
/// after the build output, the restored packages and the HintPath folders.
/// </summary>
public sealed record SymbolSettings
{
    public List<string> Directories { get; init; } = [];
}

/// <summary>What makes a folder one that can be searched for symbols, and the list of them as it is searched.</summary>
public static class SymbolDirectories
{
    /// <summary>More folders than this are not searched; the list is read on every render of a live preview.</summary>
    public const int Maximum = 32;

    /// <summary>
    /// Checks a folder as it was chosen or typed. Returns its full path, or the reason it cannot be searched.
    /// Whether the folder exists is not checked: a folder on a removable or unmounted drive stays listed, and is searched once it is back.
    /// </summary>
    public static bool TryNormalize(string? input, out string directory, out string error)
    {
        directory = "";
        error = "";
        // A path copied from Explorer's "Copy as path" arrives in quotes.
        string path = (input ?? "").Trim().Trim('"').Trim();
        if (path.Length == 0)
        {
            error = "Choose a folder.";
            return false;
        }
        // Refused like a preview assembly on a share: a library loaded from one is slow at best and unavailable at worst.
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
        {
            error = "Network folders are not searched. Copy the libraries to a folder on this computer.";
            return false;
        }
        if (!Path.IsPathFullyQualified(path))
        {
            error = @"Enter the folder's full path, such as C:\Libraries\Vendor.";
            return false;
        }
        try
        {
            directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            error = "That is not a folder path Windows accepts.";
            return false;
        }
        return true;
    }

    /// <summary>The folders as they are searched: full paths in their saved order, each once, without entries that could never be searched.</summary>
    public static IReadOnlyList<string> Normalize(IEnumerable<string?>? directories)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var entry in directories ?? [])
        {
            if (result.Count == Maximum) break;
            if (TryNormalize(entry, out var directory, out _) && seen.Add(directory)) result.Add(directory);
        }
        return result;
    }
}
