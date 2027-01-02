using System.IO;
using System.Runtime.CompilerServices;
using WpfStudio.Extensibility.Ide.Workspace;

namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// The ids by which solution files tell the kinds of projects apart.
/// </summary>
internal static class ProjectKinds
{
    // The file that makes a project one for an extension of Visual Studio.
    private const string ManifestOfExtension = "source.extension.vsixmanifest";

    private static readonly Guid SdkCSharp = new("9a19103f-16f7-4668-be54-9a1e7a4f7556");
    private static readonly Guid CSharp = new("fae04ec0-301f-11d3-bf4b-00c04f79efbc");
    private static readonly Guid VisualBasic = new("f184b08f-c81c-45f6-a57f-5abd9991f28f");
    private static readonly Guid SdkVisualBasic = new("778dae3c-4631-46ea-aa77-85c1314464d9");
    private static readonly Guid FSharp = new("f2a71f9b-5d33-465a-a702-920d77279786");

    // Rules ask for these again and again, and each time the project file would have to be read.
    private static readonly ConditionalWeakTable<IdeProject, IReadOnlyList<Guid>> s_kinds = [];
    private static readonly ConditionalWeakTable<IdeProject, string> s_capabilities = [];

    /// <summary>
    /// The kind of a project.
    /// </summary>
    /// <param name="path">The project file.</param>
    /// <param name="isSdkStyle">Whether it is a project of the .NET SDK.</param>
    /// <returns>The id. Empty for a kind that isn't known.</returns>
    public static Guid Of(string path, bool isSdkStyle) => Path.GetExtension(path).ToUpperInvariant() switch
    {
        ".CSPROJ" => isSdkStyle ? SdkCSharp : CSharp,
        ".VBPROJ" => isSdkStyle ? SdkVisualBasic : VisualBasic,
        ".FSPROJ" => FSharp,
        _         => Guid.Empty
    };

    /// <summary>
    /// Every kind that a project is of: that of its language, and those that an older project file names beside it, such as the one for WPF.
    /// </summary>
    /// <param name="project">The project.</param>
    public static IReadOnlyList<Guid> AllOf(IdeProject project) => s_kinds.GetValue(project, ReadKinds);

    /// <summary>
    /// What a project can do, in the words that extensions look for: what its language brings, and what the project file adds.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <returns>The words, with spaces between them.</returns>
    public static string CapabilitiesOf(IdeProject project) => s_capabilities.GetValue(project, ReadCapabilities);

    private static IReadOnlyList<Guid> ReadKinds(IdeProject project) =>
    [
        Of(project.Path, project.IsSdkStyle),
        .. (ProjectProperties.Declared(project, "ProjectTypeGuids") ?? "")
            .Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(text => Guid.TryParse(text, out var kind) ? kind : Guid.Empty)
            .Where(kind => kind != Guid.Empty)
    ];

    private static string ReadCapabilities(IdeProject project)
    {
        var language = Path.GetExtension(project.Path).ToUpperInvariant() switch
        {
            ".CSPROJ" => "CSharp Managed",
            ".VBPROJ" => "VB Managed",
            ".FSPROJ" => "FSharp Managed",
            _         => ""
        };

        var general = project.IsSdkStyle ? "CPS PackageReferences AssemblyReferences ProjectReferences" : "AssemblyReferences ProjectReferences";
        var extension = project.Files.Any(file => Path.GetFileName(file.Path).Equals(ManifestOfExtension, StringComparison.OrdinalIgnoreCase)) ? "Vsix" : "";

        return string.Join(' ', ((string[])[language, general, extension, .. ProjectProperties.DeclaredCapabilities(project)]).Where(word => word.Length > 0));
    }
}
