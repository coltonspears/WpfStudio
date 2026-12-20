using WpfStudio.Contracts;
using WpfStudio.Core.Wpf;

namespace WpfStudio.Core.Text.PasteAs;

/// <summary>The text to insert, or why there is none.</summary>
public sealed record PasteAsOutcome(string? Text, string? Refusal)
{
    public static PasteAsOutcome Refused(string reason) => new(null, reason);
}

/// <summary>
/// A file path on the clipboard written for the file being edited: in C# a string literal of the path relative to the
/// file's project folder; in XAML the URI WPF loads the file by, short within the same project and a full pack URI from
/// another project.
/// </summary>
public static class PasteAsPath
{
    /// <summary>
    /// The full path the clipboard text names: one line, fully qualified, optionally in quotes (as File Explorer's
    /// "Copy as path" writes it) or as a file:// address. Null when the text is anything else.
    /// </summary>
    public static string? Read(string text)
    {
        var candidate = text.Trim();
        if (candidate.Length >= 2 && candidate[0] == '"' && candidate[^1] == '"') candidate = candidate[1..^1].Trim();
        if (candidate.Length == 0 || candidate.AsSpan().IndexOfAny('\r', '\n') >= 0) return null;
        if (candidate.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            candidate = Uri.TryCreate(candidate, UriKind.Absolute, out var uri) && uri.IsFile ? uri.LocalPath : "";
        if (candidate.Length == 0 || candidate.AsSpan().IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !Path.IsPathFullyQualified(candidate)) return null;
        try
        {
            return Path.GetFullPath(candidate);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>Whether <paramref name="path"/> is <paramref name="directory"/> or lies under it. Case is ignored, as on Windows.</summary>
    public static bool IsUnder(string path, string directory)
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var full = Path.GetFullPath(path);
        return full.Equals(folder, StringComparison.OrdinalIgnoreCase)
            || (full.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && full.Length > folder.Length && full[folder.Length] is '/' or '\\');
    }

    /// <summary>
    /// The path on the clipboard for the file at <paramref name="activePath"/>. <paramref name="workspacePath"/> is the
    /// opened solution, project or folder; a path outside it and outside every loaded project is refused.
    /// </summary>
    public static PasteAsOutcome Convert(string clipboardText, PasteAsLanguage language, string activePath, IReadOnlyList<WorkspaceProject> projects, string? workspacePath)
    {
        if (Read(clipboardText) is not { } path) return PasteAsOutcome.Refused("The clipboard does not hold a file path. Copy one, for example with Copy path in Solution Explorer, and try again.");
        var root = WorkspaceRoot(workspacePath);
        var inSolution = (root is not null && IsUnder(path, root)) || projects.Any(project => IsUnder(path, ProjectDirectory(project)) || OwnsFile(project, path));
        if (!inSolution) return PasteAsOutcome.Refused("The path on the clipboard is outside the solution. Paste as path writes paths of the solution's own files.");
        var active = OwnerOf(projects, activePath);
        if (language == PasteAsLanguage.Xaml) return Xaml(path, active, projects);
        var from = active is not null ? ProjectDirectory(active) : root ?? Path.GetDirectoryName(Path.GetFullPath(activePath))!;
        return new(PasteAsCSharpString.Regular(Path.GetRelativePath(from, path).Replace('\\', '/')), null);
    }

    private static PasteAsOutcome Xaml(string path, WorkspaceProject? active, IReadOnlyList<WorkspaceProject> projects)
    {
        // The project whose items include the file; the active file's own project first when several link it.
        var owner = active is not null && OwnsFile(active, path) ? active : projects.FirstOrDefault(project => OwnsFile(project, path))
            ?? (active is not null && IsUnder(path, ProjectDirectory(active)) ? active : projects.FirstOrDefault(project => IsUnder(path, ProjectDirectory(project))));
        if (owner is null) return PasteAsOutcome.Refused("The file is not part of a loaded project, so WPF cannot load it by a pack URI. Add it to a project first.");
        var logicalPath = owner.Files.FirstOrDefault(file => file.Path.Equals(path, StringComparison.OrdinalIgnoreCase))?.LogicalPath;
        try
        {
            var uri = ProjectFileEditor.PackUri(owner.ProjectPath, path, owner.AssemblyName ?? owner.Name, logicalPath);
            if (!ReferenceEquals(owner, active)) return new(uri, null);
            // Within the same assembly, the path from the assembly's root is enough and reads better.
            var component = uri.IndexOf(";component/", StringComparison.Ordinal);
            return new(component < 0 ? uri : uri[(component + ";component".Length)..], null);
        }
        catch (ArgumentException exception)
        {
            return PasteAsOutcome.Refused(exception.Message);
        }
    }

    private static WorkspaceProject? OwnerOf(IReadOnlyList<WorkspaceProject> projects, string path) =>
        projects.FirstOrDefault(project => OwnsFile(project, path)) ?? projects.Where(project => IsUnder(path, ProjectDirectory(project))).MaxBy(project => ProjectDirectory(project).Length);

    private static bool OwnsFile(WorkspaceProject project, string path) => project.Files.Any(file => file.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    private static string ProjectDirectory(WorkspaceProject project) => Path.GetDirectoryName(Path.GetFullPath(project.ProjectPath))!;

    private static string? WorkspaceRoot(string? workspacePath)
    {
        if (string.IsNullOrWhiteSpace(workspacePath)) return null;
        var full = Path.GetFullPath(workspacePath);
        return Directory.Exists(full) ? full : Path.GetDirectoryName(full);
    }
}
