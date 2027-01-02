using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using WpfStudio.Extensibility.Ide.Workspace;

namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// The ids that a solution file gives to its projects.
/// </summary>
internal sealed partial class SolutionFile
{
    private readonly Dictionary<string, Guid> _ids = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Reads the ids.
    /// </summary>
    /// <param name="solution">The solution.</param>
    public SolutionFile(IdeSolution solution)
    {
        if (!File.Exists(solution.Path))
        {
            return;
        }

        foreach (Match project in ProjectLine().Matches(File.ReadAllText(solution.Path)))
        {
            if (Guid.TryParse(project.Groups["id"].Value, out var id))
            {
                _ids[Path.GetFullPath(Path.Combine(solution.Folder, project.Groups["path"].Value))] = id;
            }
        }
    }

    /// <summary>
    /// The id of a project. A project without one gets one that is the same every time.
    /// </summary>
    /// <param name="project">The project file.</param>
    /// <returns>The id.</returns>
    public Guid IdOf(string project) => _ids.TryGetValue(project, out var id) ? id : new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(project.ToUpperInvariant())).AsSpan(0, 16));

    [GeneratedRegex("""^Project\("\{[^"]*\}"\)\s*=\s*"[^"]*",\s*"(?<path>[^"]*)",\s*"(?<id>[^"]*)""", RegexOptions.Multiline)]
    private static partial Regex ProjectLine();
}
