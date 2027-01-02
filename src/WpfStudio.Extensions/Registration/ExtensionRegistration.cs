using WpfStudio.Extensions.Content;

namespace WpfStudio.Extensions.Registration;

/// <summary>
/// Everything an extension registers, read from its registration files.
/// </summary>
public sealed record ExtensionRegistration
{
    /// <summary>
    /// The package classes.
    /// </summary>
    public IReadOnlyList<PackageRegistration> Packages { get; init; } = [];

    /// <summary>
    /// What loads by itself.
    /// </summary>
    public IReadOnlyList<AutoLoadRegistration> AutoLoads { get; init; } = [];

    /// <summary>
    /// The tool windows.
    /// </summary>
    public IReadOnlyList<ToolWindowRegistration> ToolWindows { get; init; } = [];

    /// <summary>
    /// The options pages.
    /// </summary>
    public IReadOnlyList<OptionsPageRegistration> OptionsPages { get; init; } = [];

    /// <summary>
    /// The menu tables.
    /// </summary>
    public IReadOnlyList<MenuRegistration> Menus { get; init; } = [];

    /// <summary>
    /// The services offered to others.
    /// </summary>
    public IReadOnlyList<ServiceRegistration> Services { get; init; } = [];

    /// <summary>
    /// The conditions the extension defines.
    /// </summary>
    public IReadOnlyList<UiContextRule> Rules { get; init; } = [];

    /// <summary>
    /// The custom tools.
    /// </summary>
    public IReadOnlyList<GeneratorRegistration> Generators { get; init; } = [];

    /// <summary>
    /// The classes created by GUID.
    /// </summary>
    public IReadOnlyList<ClassRegistration> Classes { get; init; } = [];

    /// <summary>
    /// The snippet folders.
    /// </summary>
    public IReadOnlyList<FolderRegistration> Snippets { get; init; } = [];

    /// <summary>
    /// The folders with TextMate grammars.
    /// </summary>
    public IReadOnlyList<FolderRegistration> Grammars { get; init; } = [];

    /// <summary>
    /// The files that say how languages are typed.
    /// </summary>
    public IReadOnlyList<LanguageFile> LanguageFiles { get; init; } = [];

    /// <summary>
    /// The files with settings as they are at first.
    /// </summary>
    public IReadOnlyList<string> SettingsFiles { get; init; } = [];

    /// <summary>
    /// The files that describe settings for the options pages.
    /// </summary>
    public IReadOnlyList<string> SettingsManifests { get; init; } = [];

    /// <summary>
    /// The colour themes.
    /// </summary>
    public IReadOnlyList<ThemeRegistration> Themes { get; init; } = [];

    /// <summary>
    /// The folders, besides the extension's own, where its assemblies are looked for.
    /// </summary>
    public IReadOnlyList<string> ProbingFolders { get; init; } = [];

    /// <summary>
    /// The kinds of registration that WpfStudio doesn't read, such as <c>Editors</c>.
    /// </summary>
    public IReadOnlyList<string> Unread { get; init; } = [];
}
