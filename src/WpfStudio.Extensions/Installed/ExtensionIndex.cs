using WpfStudio.Extensions.Analysis;
using WpfStudio.Extensions.Packages;
using WpfStudio.Extensions.Registration;
using WpfStudio.Extensions.Settings;

namespace WpfStudio.Extensions.Installed;

/// <summary>
/// What an installed extension contributes, kept beside it. With it WpfStudio can show an extension's menus and windows
/// at start-up without reading its package or loading its code.
/// </summary>
public sealed record ExtensionIndex
{
    /// <summary>
    /// The form this version of WpfStudio writes. An index of another form is made again from the package's files.
    /// </summary>
    public const int CurrentFormat = 10;

    /// <summary>
    /// The form it was written in.
    /// </summary>
    public int Format { get; init; } = CurrentFormat;

    /// <summary>
    /// What the package says about itself.
    /// </summary>
    public required VsixManifest Manifest { get; init; }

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
    /// The files of its assemblies that add something in the way of the newer model.
    /// </summary>
    public IReadOnlyList<string> ModelLibraries { get; init; } = [];

    /// <summary>
    /// The files of its assemblies that are made for WpfStudio.
    /// </summary>
    public IReadOnlyList<string> StudioLibraries { get; init; } = [];

    /// <summary>
    /// The files of its assemblies with Roslyn code fixes or refactorings.
    /// </summary>
    public IReadOnlyList<string> CodeFixLibraries { get; init; } = [];

    /// <summary>
    /// The other extensions that it brings together or needs.
    /// </summary>
    public IReadOnlyList<Companion> Companions { get; init; } = [];

    /// <summary>
    /// The settings that it describes in a file.
    /// </summary>
    public IReadOnlyList<DeclaredCategory> Settings { get; init; } = [];

    /// <summary>
    /// The index of a package.
    /// </summary>
    public static ExtensionIndex Of(VsixContents contents) => new()
    {
        Manifest = contents.Manifest,
        Registration = contents.Registration,
        Menus = contents.Menus,
        Parts = contents.Parts,
        ModelLibraries = contents.ModelLibraries,
        StudioLibraries = contents.StudioLibraries,
        CodeFixLibraries = contents.CodeFixLibraries,
        Companions = contents.Companions,
        Settings = contents.Settings
    };
}
