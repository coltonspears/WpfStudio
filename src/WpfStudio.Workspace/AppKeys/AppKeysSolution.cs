using WpfStudio.Contracts;
using WpfStudio.Core.Text;

namespace WpfStudio.Workspace.AppKeys;

/// <summary>
/// Reads the keyboard map of the loaded projects, as the map overlay and the agents' tool both do: the WPF projects among them,
/// the documents open in the editor as they are there, and every other file from disk. It also finds a project and a window or
/// view by the name a person or an agent writes.
/// </summary>
public static class AppKeysSolution
{
    /// <summary>
    /// The projects with XAML of their own, one per project file (a project built for several frameworks is loaded once per
    /// framework), with their XAML and C# files.
    /// </summary>
    public static IReadOnlyList<AppKeysSource> Sources(IEnumerable<WorkspaceProject> projects)
    {
        ArgumentNullException.ThrowIfNull(projects);
        var sources = new List<AppKeysSource>();
        foreach (var group in projects.GroupBy(project => project.ProjectPath, StringComparer.OrdinalIgnoreCase))
        {
            var files = group.SelectMany(project => project.Files).Where(file => !file.IsGenerated && AppKeysScanner.IsSourceFile(file.Path))
                .Select(file => file.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (!files.Any(path => path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))) continue;
            sources.Add(new(group.First().Name, group.Key, files));
        }
        return [.. sources.OrderBy(source => source.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Scans the projects, reading a file from <paramref name="open"/> when the editor has it and from disk otherwise.</summary>
    public static Task<AppKeysMap> ScanAsync(IReadOnlyList<AppKeysSource> sources, IReadOnlyDictionary<string, string> open, CancellationToken token,
        IProgress<string>? progress = null, int mostFiles = AppKeysScanner.DefaultMostFiles)
    {
        ArgumentNullException.ThrowIfNull(open);
        return AppKeysScanner.ScanAsync(sources, (path, cancel) => open.TryGetValue(path, out var text) ? Task.FromResult<string?>(text) : ReadAsync(path, cancel),
            token, mostFiles, progress);
    }

    private static async Task<string?> ReadAsync(string path, CancellationToken token)
    {
        try
        {
            return File.Exists(path) ? TextEncoding.Decode(await File.ReadAllBytesAsync(path, token).ConfigureAwait(false)).Text : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>A project of the map by its name, or its project file's name with or without the extension, ignoring case.</summary>
    public static AppKeysProject? FindProject(AppKeysMap map, string name)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(name);
        var text = name.Trim();
        return map.Projects.FirstOrDefault(project => project.Name.Equals(text, StringComparison.OrdinalIgnoreCase))
            ?? map.Projects.FirstOrDefault(project => Path.GetFileName(project.Path).Equals(text, StringComparison.OrdinalIgnoreCase)
                || Path.GetFileNameWithoutExtension(project.Path).Equals(text, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A window or view of the map, in one project (by its project file) or any, by its name ("MainWindow"), its file's name ("MainWindow.xaml"), the end
    /// of its path ("Views/MainWindow.xaml"), the full name of a class that makes its keys in code ("Shop.Palette") or its key,
    /// ignoring case. The first in the map's order wins when two have the same name.
    /// </summary>
    public static AppKeysRoot? FindRoot(AppKeysMap map, string? project, string name)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(name);
        var text = name.Trim();
        var slashed = text.Replace('\\', '/');
        var roots = map.Roots.Where(root => project is null || root.Project.Equals(project, StringComparison.OrdinalIgnoreCase)).ToList();
        return roots.FirstOrDefault(root => root.Key.Equals(text, StringComparison.OrdinalIgnoreCase))
            ?? roots.FirstOrDefault(root => root.Name.Equals(text, StringComparison.OrdinalIgnoreCase))
            ?? roots.FirstOrDefault(root => IsXaml(root) && (Path.GetFileName(root.Path).Equals(text, StringComparison.OrdinalIgnoreCase)
                || root.Path.Replace('\\', '/').EndsWith("/" + slashed.TrimStart('/'), StringComparison.OrdinalIgnoreCase)))
            ?? roots.FirstOrDefault(root => root.Key.StartsWith("code:", StringComparison.Ordinal) && root.Key["code:".Length..].Equals(text, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsXaml(AppKeysRoot root) => root.Path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) && root.Key.Equals(root.Path, StringComparison.OrdinalIgnoreCase);
}
