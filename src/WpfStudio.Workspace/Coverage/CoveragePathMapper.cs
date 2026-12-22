namespace WpfStudio.Workspace.Coverage;

/// <summary>
/// Finds the workspace file a report means. A report names a file by an absolute path, or by one relative to one of its sources, and that path
/// may not exist here: a deterministic build writes <c>/_/src/...</c>, and a report can come from another machine. Such a path is matched
/// by its end against the workspace's files, the longer the match the better; two equally good matches are not guessed between.
/// </summary>
public sealed class CoveragePathMapper
{
    private readonly Dictionary<string, List<(string Path, string[] Segments)>> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _byPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, bool> _exists;

    /// <param name="exists">Whether a file is on this machine; by default, asks the file system.</param>
    public CoveragePathMapper(IEnumerable<string> workspaceFiles, Func<string, bool>? exists = null)
    {
        _exists = exists ?? File.Exists;
        foreach (var file in workspaceFiles)
        {
            var segments = Segments(file);
            if (segments.Length == 0 || !_byPath.TryAdd(Normalize(file), file)) continue;
            if (!_byName.TryGetValue(segments[^1], out var list)) _byName[segments[^1]] = list = [];
            list.Add((file, segments));
        }
    }

    /// <summary>The file, and whether it is on this machine; null for a file that is generated, or a class without one.</summary>
    public (string Path, bool IsLocal)? Map(IReadOnlyList<string> sources, string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        var candidates = IsRooted(fileName) || sources.Count == 0 ? [fileName] : sources.Select(source => Join(source, fileName)).ToArray();
        if (candidates.Any(IsGenerated)) return null;
        foreach (var candidate in candidates) if (_byPath.TryGetValue(Normalize(candidate), out var known)) return (known, true);
        foreach (var candidate in candidates) if (IsRooted(candidate) && _exists(candidate)) return (Path.GetFullPath(candidate), true);
        foreach (var candidate in candidates) if (BySuffix(candidate) is { } found) return (found, true);
        return (candidates[0], false);
    }

    private string? BySuffix(string path)
    {
        var segments = Segments(path);
        if (segments.Length == 0 || !_byName.TryGetValue(segments[^1], out var files)) return null;
        string? best = null;
        int score = 0;
        bool isTied = false;
        foreach (var (file, fileSegments) in files)
        {
            int same = 0;
            while (same < segments.Length && same < fileSegments.Length && segments[^(same + 1)].Equals(fileSegments[^(same + 1)], StringComparison.OrdinalIgnoreCase)) same++;
            if (same > score)
            {
                best = file;
                score = same;
                isTied = false;
            }
            else if (same == score) isTied = true;
        }
        return isTied ? null : best;
    }

    /// <summary>
    /// Code the build wrote rather than a person: anything under obj, and the files that XAML, resources and designers generate. Their lines
    /// would only lower the numbers, and nobody can write a test for them.
    /// </summary>
    public static bool IsGenerated(string path)
    {
        var segments = Segments(path);
        if (segments.Length == 0) return false;
        if (segments[..^1].Any(segment => segment.Equals("obj", StringComparison.OrdinalIgnoreCase))) return true;
        var name = segments[^1];
        return name.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".AssemblyInfo.cs", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".AssemblyAttributes.cs", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Rooted on Windows or elsewhere, whatever machine this runs on: reports are read where they were not written.</summary>
    private static bool IsRooted(string path) =>
        path.StartsWith('/') || path.StartsWith('\\') || path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/';

    private static string Join(string source, string fileName)
    {
        if (source.EndsWith('/') || source.EndsWith('\\')) return source + fileName;
        return source + (source.Contains('\\') ? '\\' : '/') + fileName;
    }

    private static string Normalize(string path) => path.Replace('\\', '/');

    private static string[] Segments(string path) => path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
}
