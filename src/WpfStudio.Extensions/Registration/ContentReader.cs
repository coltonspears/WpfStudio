using WpfStudio.Extensions.Content;

namespace WpfStudio.Extensions.Registration;

/// <summary>
/// Reads which files without code an extension registers.
/// </summary>
internal static class ContentReader
{
    /// <summary>
    /// Reads the folders with snippets: <c>Languages\CodeExpansions\(language)\Paths</c>, where each value is a folder.
    /// </summary>
    /// <param name="sections">The sections below <c>Languages</c>.</param>
    public static IReadOnlyList<FolderRegistration> ReadSnippets(IEnumerable<PkgdefSection> sections) =>
    [
        .. sections
            .Where(section => section.Parts.Count == 4 && Is(section.Parts[1], "CodeExpansions") && Is(section.Parts[3], "Paths"))
            .SelectMany(section => WithText(section).Select(value => new FolderRegistration(value.Name, section.Parts[2], PlainPath(value.Text))))
    ];

    /// <summary>
    /// Reads the folders with grammars: <c>TextMate\Repositories</c>, where each value is a folder.
    /// </summary>
    /// <param name="sections">The sections below <c>TextMate</c>.</param>
    public static IReadOnlyList<FolderRegistration> ReadGrammars(IEnumerable<PkgdefSection> sections) =>
    [
        .. sections
            .Where(section => section.Parts.Count == 2 && Is(section.Parts[1], "Repositories"))
            .SelectMany(section => WithText(section).Select(value => new FolderRegistration(value.Name, "", PlainPath(value.Text))))
    ];

    /// <summary>
    /// Reads which files say how languages are typed: <c>TextMate\LanguageConfiguration\GrammarMapping</c> and <c>…\ContentTypeMapping</c>.
    /// </summary>
    /// <param name="sections">The sections below <c>TextMate</c>.</param>
    public static IReadOnlyList<LanguageFile> ReadLanguageFiles(IEnumerable<PkgdefSection> sections) =>
    [
        .. sections
            .Where(section => section.Parts.Count == 3 && Is(section.Parts[1], "LanguageConfiguration"))
            .SelectMany(section => WithText(section).Select(value => new LanguageFile(value.Name, PlainPath(value.Text))))
    ];

    /// <summary>
    /// Reads the files with settings: <c>OpenFolder\Settings\VSWorkspaceSettings\(name)</c>, whose default value is the file.
    /// </summary>
    /// <param name="sections">The sections below <c>OpenFolder</c>.</param>
    public static IReadOnlyList<string> ReadSettings(IEnumerable<PkgdefSection> sections) =>
    [
        .. sections
            .Where(section => section.Parts.Count == 4 && Is(section.Parts[1], "Settings") && Is(section.Parts[2], "VSWorkspaceSettings"))
            .SelectMany(WithText)
            .Select(value => PlainPath(value.Text))
    ];

    /// <summary>
    /// Reads which files describe settings: <c>SettingsManifests\(package)</c>, whose value <c>ManifestPath</c> is the file.
    /// </summary>
    /// <param name="sections">The sections below <c>SettingsManifests</c>.</param>
    public static IReadOnlyList<string> ReadManifests(IEnumerable<PkgdefSection> sections) =>
    [
        .. sections
            .Select(section => PlainPath(section.Text("ManifestPath")))
            .Where(path => path.Length > 0)
    ];

    private static IEnumerable<PkgdefValue> WithText(PkgdefSection section) => section.Values.Where(value => value.Text is { Length: > 0 });

    private static bool Is(string part, string name) => part.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static string PlainPath(string? path) => (path ?? "").Replace('\\', '/').Trim('/');
}
