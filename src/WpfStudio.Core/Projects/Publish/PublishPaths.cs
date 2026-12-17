using System.Text.RegularExpressions;

namespace WpfStudio.Core.Projects.Publish;

/// <summary>
/// The output folder as a full path. Profiles written by Visual Studio use backslashes and sometimes MSBuild properties such
/// as <c>$(Configuration)</c>; the ones a folder profile can hold are worked out here, and anything else is left as written,
/// so the caller can tell the folder is unknown rather than guess.
/// </summary>
public static partial class PublishPaths
{
    /// <param name="folder">The folder as written: relative to the project folder or absolute.</param>
    /// <param name="profileDirectory">The folder of the .pubxml, for <c>$(MSBuildThisFileDirectory)</c>.</param>
    public static string Resolve(string folder, string projectDirectory, PublishSettings? settings = null, string? profileDirectory = null)
    {
        var separator = Path.DirectorySeparatorChar.ToString();
        var expanded = Property().Replace(folder.Trim(), match => match.Groups[1].Value.ToLowerInvariant() switch
        {
            "configuration" when settings is not null => settings.Configuration,
            "targetframework" when settings is not null => settings.TargetFramework,
            "runtimeidentifier" when settings is not null => settings.RuntimeIdentifier,
            "msbuildprojectdirectory" => projectDirectory.TrimEnd('\\', '/'),
            "projectdir" => projectDirectory.TrimEnd('\\', '/') + separator,
            "msbuildthisfiledirectory" when profileDirectory is not null => profileDirectory.TrimEnd('\\', '/') + separator,
            _ => match.Value,
        });
        // Both separators mean a folder here, whichever system wrote the profile.
        expanded = expanded.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        return Trim(Path.IsPathFullyQualified(expanded) ? Path.GetFullPath(expanded) : Path.GetFullPath(expanded, projectDirectory));
    }

    /// <summary>The path without a separator at the end, except for a root such as <c>C:\</c> or <c>/</c>.</summary>
    public static string Trim(string path)
    {
        var root = Path.GetPathRoot(path) ?? "";
        var trimmed = path.TrimEnd('\\', '/');
        return trimmed.Length < root.Length ? root : trimmed;
    }

    /// <summary>The same folder, ignoring case and a separator at the end (Windows paths ignore case; refusing more is the safe side).</summary>
    public static bool Same(string first, string second) => string.Equals(Trim(first), Trim(second), StringComparison.OrdinalIgnoreCase);

    /// <summary>True when <paramref name="path"/> is <paramref name="folder"/> or inside it.</summary>
    public static bool IsInside(string path, string folder)
    {
        var parent = Trim(folder);
        var child = Trim(path);
        if (string.Equals(child, parent, StringComparison.OrdinalIgnoreCase)) return true;
        var prefix = parent.EndsWith(Path.DirectorySeparatorChar) || parent.EndsWith(Path.AltDirectorySeparatorChar) ? parent : parent + Path.DirectorySeparatorChar;
        return child.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary><paramref name="path"/> relative to <paramref name="folder"/> when it is inside it, otherwise the full path.</summary>
    public static string Display(string path, string folder) =>
        IsInside(path, folder) && !Same(path, folder) ? Path.GetRelativePath(folder, path) + Path.DirectorySeparatorChar : Trim(path) + (Path.GetPathRoot(path) == Trim(path) ? "" : Path.DirectorySeparatorChar.ToString());

    [GeneratedRegex(@"\$\(([A-Za-z_][A-Za-z0-9_\-]*)\)")]
    private static partial Regex Property();
}
