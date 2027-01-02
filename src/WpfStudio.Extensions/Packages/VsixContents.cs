using WpfStudio.Extensions.Analysis;
using WpfStudio.Extensions.Registration;
using WpfStudio.Extensions.Settings;

namespace WpfStudio.Extensions.Packages;

/// <summary>
/// Everything that can be known about a package without running any of its code.
/// </summary>
public sealed record VsixContents
{
    // What extensions depend on besides other extensions: .NET, and parts of Visual Studio.
    private const string PartOfVisualStudio = "Microsoft.";

    private const string ModelMark = "Microsoft.VisualStudio.Extensibility.VisualStudioContributionAttribute";

    private static readonly string[] s_codeFixMarks =
    [
        "Microsoft.CodeAnalysis.CodeFixes.ExportCodeFixProviderAttribute",
        "Microsoft.CodeAnalysis.CodeRefactorings.ExportCodeRefactoringProviderAttribute"
    ];

    /// <summary>
    /// What the package says about itself.
    /// </summary>
    public required VsixManifest Manifest { get; init; }

    /// <summary>
    /// Its files.
    /// </summary>
    public IReadOnlyList<VsixFile> Files { get; init; } = [];

    /// <summary>
    /// Whether it carries a digital signature, valid or not.
    /// </summary>
    public bool IsSigned { get; init; }

    /// <summary>
    /// The text of its licence. Empty when it has none that can be shown as text.
    /// </summary>
    public string LicenseText { get; init; } = "";

    /// <summary>
    /// What it registers.
    /// </summary>
    public ExtensionRegistration Registration { get; init; } = new();

    /// <summary>
    /// Its menus.
    /// </summary>
    public IReadOnlyList<PackageMenus> Menus { get; init; } = [];

    /// <summary>
    /// What it exports to the editor and others.
    /// </summary>
    public IReadOnlyList<ExportedPart> Parts { get; init; } = [];

    /// <summary>
    /// What its assemblies use.
    /// </summary>
    public IReadOnlyList<AssemblyUse> Assemblies { get; init; } = [];

    /// <summary>
    /// The extensions it brings together, when it is a pack.
    /// </summary>
    public IReadOnlyList<Companion> PackMembers { get; init; } = [];

    /// <summary>
    /// The settings that it describes in a file.
    /// </summary>
    public IReadOnlyList<DeclaredCategory> Settings { get; init; } = [];

    /// <summary>
    /// The other extensions that belong to it: those of a pack, and those it needs.
    /// </summary>
    public IReadOnlyList<Companion> Companions =>
    [
        .. Manifest.Dependencies
            .Where(needed => needed.Id.Length > 0 && !needed.Id.StartsWith(PartOfVisualStudio, StringComparison.OrdinalIgnoreCase))
            .Select(needed => new Companion(needed.Id, needed.DisplayName.Length > 0 ? needed.DisplayName : needed.Id) { IsNeeded = true })
            .Concat(PackMembers)
            .Where(companion => !companion.Id.Equals(Manifest.Id, StringComparison.OrdinalIgnoreCase))
            .DistinctBy(companion => companion.Id, StringComparer.OrdinalIgnoreCase)
    ];

    /// <summary>
    /// The files of the assemblies that add something in the way of the newer model.
    /// </summary>
    public IReadOnlyList<string> ModelLibraries =>
    [
        .. Assemblies
            .Where(assembly => !VisualStudioAssemblies.IsPartOfVisualStudio(assembly.Name) && assembly.Uses.Any(use => use.Type == ModelMark))
            .Select(assembly => assembly.Path)
    ];

    /// <summary>
    /// The files of the assemblies that are made for WpfStudio.
    /// </summary>
    public IReadOnlyList<string> StudioLibraries =>
    [
        .. Manifest.Assets
            .Where(asset => asset.IsOfType(VsixAsset.StudioType) && asset.Path.Length > 0)
            .Select(asset => asset.Path)
    ];

    /// <summary>
    /// The files of the assemblies with Roslyn code fixes or refactorings.
    /// </summary>
    public IReadOnlyList<string> CodeFixLibraries =>
    [
        .. Assemblies
            .Where(assembly => assembly.Uses.Any(use => s_codeFixMarks.Contains(use.Type)))
            .Select(assembly => assembly.Path)
    ];

    /// <summary>
    /// What could not be read, in words for the user.
    /// </summary>
    public IReadOnlyList<string> Problems { get; init; } = [];
}
