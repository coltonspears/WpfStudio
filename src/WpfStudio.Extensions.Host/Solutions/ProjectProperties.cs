using System.IO;
using System.Xml.Linq;
using WpfStudio.Extensibility.Ide.Workspace;

namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// The build properties of a project: those WpfStudio knows from its last reading, and those the project file says plainly.
/// </summary>
internal static class ProjectProperties
{
    /// <summary>
    /// Reads a property.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="solution">The solution it is in.</param>
    /// <param name="configuration">The configuration that builds use.</param>
    /// <param name="name">The property.</param>
    /// <returns>Its value, or null.</returns>
    public static string? Read(IdeProject project, IdeSolution solution, string configuration, string name) => name.ToUpperInvariant() switch
    {
        "ASSEMBLYNAME"                                     => project.AssemblyName,
        "ROOTNAMESPACE"                                    => Declared(project, name) ?? NamespaceOf(project),
        "TARGETFRAMEWORK"                                  => project.TargetFramework,
        "TARGETFRAMEWORKMONIKER"                           => project.TargetFrameworkMoniker,
        "TARGETPATH"                                       => project.OutputFile,
        "TARGETDIR"                                        => FolderOf(project.OutputFile),
        "TARGETFILENAME"                                   => Path.GetFileName(project.OutputFile),
        "TARGETNAME"                                       => Path.GetFileNameWithoutExtension(project.OutputFile),
        "TARGETEXT"                                        => Path.GetExtension(project.OutputFile),
        "OUTPUTTYPE" when Declared(project, name) is null  => project.IsExecutable ? "Exe" : "Library",
        "MSBUILDPROJECTFULLPATH" or "PROJECTPATH"          => project.Path,
        "MSBUILDPROJECTDIRECTORY"                          => project.Folder,
        "PROJECTDIR"                                       => project.Folder + Path.DirectorySeparatorChar,
        "MSBUILDPROJECTNAME" or "PROJECTNAME"              => Path.GetFileNameWithoutExtension(project.Path),
        "MSBUILDPROJECTFILE" or "PROJECTFILENAME"          => Path.GetFileName(project.Path),
        "MSBUILDPROJECTEXTENSION" or "PROJECTEXT"          => Path.GetExtension(project.Path),
        "SOLUTIONPATH"                                     => solution.Path,
        "SOLUTIONDIR"                                      => solution.Folder + Path.DirectorySeparatorChar,
        "SOLUTIONNAME"                                     => solution.Name,
        "CONFIGURATION"                                    => configuration,
        "PLATFORM"                                         => "AnyCPU",
        _                                                  => Declared(project, name)
    };

    /// <summary>
    /// Every property that the project file says plainly.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <returns>The names.</returns>
    public static IEnumerable<string> DeclaredNames(IdeProject project) => Plain(project).Select(property => property.Name.LocalName).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A property as the project file says it. Null when it doesn't, or not plainly.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="name">The property.</param>
    public static string? Declared(IdeProject project, string name) =>
        Plain(project).LastOrDefault(property => property.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value.Trim();

    /// <summary>
    /// What the project file says that the project can do.
    /// </summary>
    /// <param name="project">The project.</param>
    public static IEnumerable<string> DeclaredCapabilities(IdeProject project) => PlainIn(project, "ItemGroup")
        .Where(item => item.Name.LocalName == "ProjectCapability")
        .SelectMany(item => (item.Attribute("Include")?.Value ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));

    // What the .NET SDK takes when the project file names none.
    private static string NamespaceOf(IdeProject project) => Path.GetFileNameWithoutExtension(project.Path).Replace(' ', '_');

    private static string? FolderOf(string? file) => Path.GetDirectoryName(file) is { Length: > 0 } folder ? folder + Path.DirectorySeparatorChar : null;

    private static IEnumerable<XElement> Plain(IdeProject project) => PlainIn(project, "PropertyGroup");

    // A value under a condition, or made from another property, is known only after the build has worked it out.
    private static IEnumerable<XElement> PlainIn(IdeProject project, string groups)
    {
        try
        {
            return
            [
                .. XDocument.Load(project.Path).Root?.Elements()
                    .Where(group => group.Name.LocalName == groups && group.Attribute("Condition") is null)
                    .Elements()
                    .Where(property => property.Attribute("Condition") is null && !property.Value.Contains("$(", StringComparison.Ordinal)) ?? []
            ];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return [];
        }
    }
}
