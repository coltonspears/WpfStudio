using System.Security.Cryptography;
using System.Text;

namespace WpfStudio.Core.Build.Insights;

/// <summary>
/// Which projects a timed build covered, as a short key that two runs share only when they loaded the same projects.
/// The readable scope ("Shop.sln (12 of 87 projects loaded)") says how many; this says which, so a build of a different
/// set of the same size is not compared with it. The key is a hash of the project paths relative to the workspace's
/// folder, so the history file holds no project path.
/// </summary>
public static class BuildInsightScopeKey
{
    /// <summary>
    /// The key of <paramref name="projects"/> loaded in <paramref name="workspace"/>. Order, duplicates, letter case and the
    /// kind of path separator do not change it.
    /// </summary>
    public static string For(string workspace, IEnumerable<string> projects)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(workspace)) ?? "";
        var names = projects
            .Select(project => Path.GetRelativePath(folder, Path.GetFullPath(project)).Replace('\\', '/').ToUpperInvariant())
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', names))))[..16];
    }
}
