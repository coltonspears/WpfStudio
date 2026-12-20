using System.Text;

namespace WpfStudio.Core.Scratchpad;

/// <summary>A scratchpad on disk, as the open list shows it.</summary>
public sealed record ScratchpadFile(string Path, string Name, DateTime LastChanged, string FirstCodeLine)
{
    public string DisplayName => System.IO.Path.GetFileNameWithoutExtension(Name);
}

/// <summary>
/// The scratchpads folder in the data folder: one C# file per scratchpad, named "Scratch 1.cs", "Scratch 2.cs" and on unless
/// renamed. Every change stays inside the folder: names with path characters are refused rather than cleaned, so a rename can
/// never move or overwrite a file somewhere else.
/// </summary>
public sealed class ScratchpadStore(string folder)
{
    public const string FolderName = "scratchpads";
    public const string Extension = ".cs";
    private const string BaseName = "Scratch";
    private const int MaxNameLength = 100;

    /// <summary>Characters Windows refuses in a file name, refused on every system so a scratchpad folder can move between them.</summary>
    private static readonly char[] ForbiddenCharacters = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public string Folder { get; } = System.IO.Path.GetFullPath(folder);

    public static ScratchpadStore InDataDirectory(string dataDirectory) => new(System.IO.Path.Combine(dataDirectory, FolderName));

    /// <summary>True for a .cs file directly inside the scratchpads folder, whether or not it exists yet.</summary>
    public bool Contains(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string full;
        try
        {
            full = System.IO.Path.GetFullPath(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
        return full.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)
            && string.Equals(System.IO.Path.GetDirectoryName(full), System.IO.Path.TrimEndingDirectorySeparator(Folder), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>"Scratch N.cs" with the lowest N from 1 that no file in the folder uses, compared without case.</summary>
    public string NextName()
    {
        var taken = Directory.Exists(Folder)
            ? Directory.EnumerateFiles(Folder).Select(System.IO.Path.GetFileName).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase)
            : [];
        for (var number = 1; ; number++)
        {
            var name = $"{BaseName} {number}{Extension}";
            if (!taken.Contains(name)) return name;
        }
    }

    /// <summary>Writes a new scratchpad with the starting program and returns its path. A name taken in the meantime moves on to the next.</summary>
    public string Create(Func<string, string>? content = null)
    {
        Directory.CreateDirectory(Folder);
        for (var attempt = 0; ; attempt++)
        {
            var name = NextName();
            var path = System.IO.Path.Combine(Folder, name);
            try
            {
                // CreateNew: another window creating a scratchpad at the same moment must not lose its file to this one.
                using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                writer.Write((content ?? ScratchpadTemplate.StartingProgram)(System.IO.Path.GetFileNameWithoutExtension(name)));
                return path;
            }
            catch (IOException) when (attempt < 20 && File.Exists(path)) { }
        }
    }

    /// <summary>Every scratchpad, the most recently changed first; files that cannot be read still show, with an empty first line.</summary>
    public IReadOnlyList<ScratchpadFile> List()
    {
        if (!Directory.Exists(Folder)) return [];
        return new DirectoryInfo(Folder).EnumerateFiles("*" + Extension)
            .Where(file => file.Extension.Equals(Extension, StringComparison.OrdinalIgnoreCase))
            .Select(file => new ScratchpadFile(file.FullName, file.Name, file.LastWriteTime, ReadFirstCodeLine(file.FullName)))
            .OrderByDescending(file => file.LastChanged).ThenBy(file => file.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>
    /// Renames a scratchpad within the folder and returns its new path. ".cs" is added when missing. Throws
    /// <see cref="InvalidOperationException"/> with a sentence for the user when the name cannot be used.
    /// </summary>
    public string Rename(string path, string newName)
    {
        if (!Contains(path) || !File.Exists(path)) throw new InvalidOperationException("That scratchpad no longer exists.");
        var name = WithExtension(newName.Trim());
        if (NameError(name) is { } error) throw new InvalidOperationException(error);
        var target = System.IO.Path.Combine(Folder, name);
        var source = System.IO.Path.GetFullPath(path);
        if (string.Equals(source, target, StringComparison.Ordinal)) return source;
        // A change of case only is still a rename; any other file with the name in any case is another scratchpad (and on a
        // case-sensitive disk, "taken.cs" beside "Taken.cs" would be two scratchpads the list cannot tell apart).
        var taken = Directory.EnumerateFiles(Folder).Any(file => System.IO.Path.GetFileName(file).Equals(name, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(System.IO.Path.GetFullPath(file), source, StringComparison.OrdinalIgnoreCase));
        if (taken)
            throw new InvalidOperationException($"A scratchpad called {System.IO.Path.GetFileNameWithoutExtension(name)} already exists.");
        File.Move(source, target);
        return target;
    }

    /// <summary>Deletes a scratchpad. Paths outside the folder are refused.</summary>
    public void Delete(string path)
    {
        if (!Contains(path)) throw new InvalidOperationException("Only scratchpads can be deleted here.");
        File.Delete(path);
    }

    /// <summary>The name with ".cs" at the end, unless it already ends so.</summary>
    public static string WithExtension(string name) => name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) ? name : name + Extension;

    /// <summary>Why <paramref name="name"/> (with or without ".cs") cannot name a scratchpad, or null when it can.</summary>
    public static string? NameError(string? name)
    {
        var trimmed = (name ?? "").Trim();
        var stem = trimmed.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) ? trimmed[..^Extension.Length] : trimmed;
        if (stem.Trim().Length == 0) return "Enter a name.";
        if (trimmed.IndexOfAny(ForbiddenCharacters) >= 0 || trimmed.Any(char.IsControl)) return "A name cannot contain \\ / : * ? \" < > | or control characters.";
        if (stem is "." or ".." || stem.EndsWith('.') || stem.EndsWith(' ')) return "A name cannot end with a dot or a space.";
        if (ReservedNames.Contains(stem.Split('.')[0])) return $"{stem} is a name Windows keeps for a device.";
        if (stem.Length > MaxNameLength) return $"Use at most {MaxNameLength} characters.";
        return null;
    }

    private static string ReadFirstCodeLine(string path)
    {
        try
        {
            // The first lines are enough: a scratchpad's code starts near the top, and a huge file must not slow the list.
            using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var buffer = new char[8192];
            var read = reader.ReadBlock(buffer, 0, buffer.Length);
            return FirstCodeLine(new string(buffer, 0, read));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    /// <summary>
    /// The first line that is code: not blank, not a <c>#!</c> or <c>#:</c> directive, not a comment, not a using directive and not
    /// the starting program's <c>Console.OutputEncoding</c> line.
    /// Trimmed and cut to 120 characters for the list.
    /// </summary>
    public static string FirstCodeLine(string text)
    {
        var inBlockComment = false;
        foreach (var raw in text.TrimStart('\uFEFF').Split('\n'))
        {
            var line = raw.Trim();
            if (inBlockComment)
            {
                var end = line.IndexOf("*/", StringComparison.Ordinal);
                if (end < 0) continue;
                inBlockComment = false;
                line = line[(end + 2)..].Trim();
            }
            if (line.StartsWith("/*", StringComparison.Ordinal))
            {
                var end = line.IndexOf("*/", 2, StringComparison.Ordinal);
                if (end < 0)
                {
                    inBlockComment = true;
                    continue;
                }
                line = line[(end + 2)..].Trim();
            }
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith("#!", StringComparison.Ordinal) || line.StartsWith("#:", StringComparison.Ordinal)) continue;
            if (line.StartsWith("using ", StringComparison.Ordinal) && line.EndsWith(';') && !line.Contains('(', StringComparison.Ordinal)) continue;
            // The starting program's encoding line says nothing about what the scratchpad is for.
            if (line.StartsWith("Console.OutputEncoding", StringComparison.Ordinal)) continue;
            return line.Length <= 120 ? line : line[..119] + "…";
        }
        return "";
    }
}
