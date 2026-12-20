using System.Text.RegularExpressions;

namespace WpfStudio.Core.ChoiceInputs;

public enum ChoiceInputPathKind { File, Folder }

/// <summary>
/// The mark beside a typed file or folder path: whether something is there. A relative path is read from a base folder, as
/// the program that uses it will; a path holding an MSBuild property or an environment variable is not checked, since only
/// the program that expands it knows what it becomes.
/// </summary>
public static partial class ChoiceInputPaths
{
    /// <summary>The full path to look at, or null when there is nothing to check: empty text, a variable, or characters no path holds.</summary>
    public static string? Resolve(string? text, string baseDirectory)
    {
        var path = (text ?? "").Trim().Trim('"');
        if (path.Length == 0 || HasVariable(path) || InvalidCharacter(path) is not null) return null;
        try
        {
            return Path.GetFullPath(Path.IsPathFullyQualified(path) ? path : Path.Combine(baseDirectory, path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>True when the path holds <c>$(Name)</c> or <c>%NAME%</c>, which only the program that reads it expands.</summary>
    public static bool HasVariable(string path) => path.Contains("$(", StringComparison.Ordinal) || EnvironmentReference().IsMatch(path);

    /// <summary>
    /// What to say beside the path, or null when it is fine or cannot be checked. <paramref name="fileExists"/> and
    /// <paramref name="folderExists"/> look at the disk; they are parameters so the rule can be checked without one.
    /// </summary>
    public static string? Note(string? text, string baseDirectory, ChoiceInputPathKind kind, Func<string, bool> fileExists, Func<string, bool> folderExists)
    {
        var typed = (text ?? "").Trim().Trim('"');
        if (typed.Length == 0 || HasVariable(typed)) return null;
        if (InvalidCharacter(typed) is { } bad) return $"A Windows path cannot contain {bad}.";
        if (Resolve(typed, baseDirectory) is not { } full) return null;
        return kind == ChoiceInputPathKind.File
            ? fileExists(full) ? null : folderExists(full) ? "This is a folder. Choose the program file in it." : "There is no file at this path yet. Build it or choose another, or the profile cannot start."
            : folderExists(full) ? null : fileExists(full) ? "This is a file. Choose the folder that holds it." : "There is no folder at this path. The program cannot start in a folder that does not exist.";
    }

    /// <summary>The same as <see cref="Note(string?, string, ChoiceInputPathKind, Func{string, bool}, Func{string, bool})"/> against the disk, off the calling thread.</summary>
    public static Task<string?> NoteAsync(string? text, string baseDirectory, ChoiceInputPathKind kind, CancellationToken cancellationToken) =>
        Task.Run(() => Note(text, baseDirectory, kind, File.Exists, Directory.Exists), cancellationToken);

    /// <summary>The first character Windows refuses in a path, quoted; null when there is none. A \\?\ prefix keeps its question mark.</summary>
    public static string? InvalidCharacter(string path)
    {
        var start = path.StartsWith(@"\\?\", StringComparison.Ordinal) ? 4 : 0;
        for (var i = start; i < path.Length; i++)
        {
            var c = path[i];
            if (c < ' ') return "a tab or another control character";
            if (c is '<' or '>' or '"' or '|' or '?' or '*') return $"“{c}”";
            // A colon belongs only after a drive letter.
            if (c == ':' && i != start + 1) return "“:” except after a drive letter";
        }
        return null;
    }

    [GeneratedRegex(@"%[A-Za-z_][A-Za-z0-9_()]*%", RegexOptions.CultureInvariant)]
    private static partial Regex EnvironmentReference();
}
