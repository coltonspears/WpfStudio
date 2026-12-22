using System.Globalization;

namespace WpfStudio.Core.Projects.Dependencies;

/// <summary>
/// Framework names and paths as restore files write them. A restore file is read on the machine that wrote it, but tests and
/// copied files mean its paths can be in either system's style, so they are handled as text rather than through <see cref="Path"/>.
/// </summary>
public static class DependencyNames
{
    /// <summary>
    /// The short name of a framework: <c>.NETCoreApp,Version=v8.0</c> is <c>net8.0</c>, <c>.NETFramework,Version=v4.7.2</c> is
    /// <c>net472</c>. A name that is short already comes back as it is.
    /// </summary>
    public static string ShortFramework(string name)
    {
        if (!name.StartsWith('.')) return name;
        var parts = name.Split(',', StringSplitOptions.TrimEntries);
        var version = parts.Skip(1).FirstOrDefault(part => part.StartsWith("Version=", StringComparison.OrdinalIgnoreCase))?["Version=".Length..].TrimStart('v', 'V');
        if (string.IsNullOrEmpty(version)) return name;
        var identifier = parts[0];
        if (identifier.Equals(".NETCoreApp", StringComparison.OrdinalIgnoreCase))
            return int.TryParse(version.Split('.')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major) && major >= 5 ? "net" + version : "netcoreapp" + version;
        if (identifier.Equals(".NETStandard", StringComparison.OrdinalIgnoreCase)) return "netstandard" + version;
        if (identifier.Equals(".NETFramework", StringComparison.OrdinalIgnoreCase)) return "net" + version.Replace(".", "", StringComparison.Ordinal);
        return name;
    }

    /// <summary>
    /// Whether a restore graph's name and a target framework name the same framework: <c>net8.0-windows7.0</c> (as restore
    /// writes it) and <c>net8.0-windows</c> (as the project does), or a long name and its short one.
    /// </summary>
    public static bool SameFramework(string first, string second)
    {
        if (string.Equals(first, second, StringComparison.OrdinalIgnoreCase)) return true;
        string a = ShortFramework(first), b = ShortFramework(second);
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase) || string.Equals(WithoutPlatformVersion(a), WithoutPlatformVersion(b), StringComparison.OrdinalIgnoreCase);
    }

    private static string WithoutPlatformVersion(string framework)
    {
        var dash = framework.LastIndexOf('-');
        return dash < 0 ? framework : framework.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '.') is { } trimmed && trimmed.Length > dash ? trimmed : framework;
    }

    /// <summary>
    /// The full path that <paramref name="relative"/> names from the folder of <paramref name="baseFile"/>, in the base's style:
    /// backslashes when the base has them or a drive letter, slashes otherwise. <c>.</c> and <c>..</c> are resolved as text.
    /// </summary>
    public static string Resolve(string baseFile, string relative)
    {
        bool windows = baseFile.Contains('\\', StringComparison.Ordinal) || baseFile.Length > 1 && baseFile[1] == ':';
        char separator = windows ? '\\' : '/';
        if (IsRooted(relative)) return relative.Replace(windows ? '/' : '\\', separator);
        var parts = baseFile.Split('/', '\\').ToList();
        if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
        // Empty parts at the start keep a leading slash, or the two of a network path.
        int fixedParts = parts.TakeWhile(part => part.Length == 0).Count() + (parts.Count > 0 && parts[0].EndsWith(':') ? 1 : 0);
        foreach (var part in relative.Split('/', '\\'))
        {
            if (part.Length == 0 || part == ".") continue;
            if (part == "..")
            {
                if (parts.Count > fixedParts) parts.RemoveAt(parts.Count - 1);
                continue;
            }
            parts.Add(part);
        }
        return string.Join(separator, parts);
    }

    /// <summary>Whether two paths name the same file, whichever separators they use; the case is ignored, as Windows ignores it.</summary>
    public static bool SamePath(string? first, string? second) =>
        first is not null && second is not null && string.Equals(Normalize(first), Normalize(second), StringComparison.OrdinalIgnoreCase);

    /// <summary>The last part of a path in either style.</summary>
    public static string FileName(string path) => path[(path.LastIndexOfAny(['/', '\\']) + 1)..];

    /// <summary>A path with forward slashes and no trailing separator, for comparing.</summary>
    public static string Normalize(string path) => path.Replace('\\', '/').TrimEnd('/');

    private static bool IsRooted(string path) => path.StartsWith('/') || path.StartsWith('\\') || path.Length > 1 && path[1] == ':';
}
