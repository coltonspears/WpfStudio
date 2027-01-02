using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensions.Installed;
using WpfStudio.Extensions.Packages;
using WpfStudio.Extensions.Themes;

namespace WpfStudio.Extensions.Content;

/// <summary>
/// Collects the files without code that running extensions bring.
/// </summary>
/// <param name="messenger">Tells of new ones.</param>
public sealed class ExtensionFiles(IMessenger messenger) : IExtensionFiles
{
    private readonly List<AddedExtension> _extensions = [];

    /// <inheritdoc/>
    public IReadOnlyList<string> Analyzers =>
    [
        .. _extensions
            .SelectMany(extension => extension.Index.Manifest.Assets
                .Where(asset => asset.IsOfType(VsixAsset.AnalyzerType) && asset.Path.Length > 0)
                .Select(asset => asset.Path)
                .Concat(extension.Index.CodeFixLibraries)
                .Select(extension.PathOf))
            .Distinct(StringComparer.OrdinalIgnoreCase)
    ];

    /// <inheritdoc/>
    public IReadOnlyList<ExtensionTheme> Themes => [.. _extensions.SelectMany(extension => extension.Index.Registration.Themes.Select(ExtensionTheme.Of))];

    /// <inheritdoc/>
    public IReadOnlyList<string> Grammars => [.. _extensions.SelectMany(extension => extension.Index.Registration.Grammars.Select(grammars => extension.PathOf(grammars.Folder)))];

    /// <inheritdoc/>
    public IReadOnlyList<LanguageFile> LanguageFiles =>
    [
        .. _extensions.SelectMany(extension => extension.Index.Registration.LanguageFiles.Select(file => file with
        {
            File = extension.PathOf(file.File)
        }))
    ];

    /// <inheritdoc/>
    public IReadOnlyList<SnippetFolder> Snippets =>
        [.. _extensions.SelectMany(extension => extension.Index.Registration.Snippets.Select(snippets => new SnippetFolder(snippets.Scope, extension.PathOf(snippets.Folder))))];

    /// <inheritdoc/>
    public void Add(ExtensionIndex extension, string folder)
    {
        _extensions.Add(new AddedExtension(extension, folder));
        messenger.Send(new ExtensionFilesAddedMessage());
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> SettingsOf(string extension) =>
    [
        .. _extensions
            .Where(added => added.Index.Manifest.Id.Equals(extension, StringComparison.OrdinalIgnoreCase))
            .SelectMany(added => added.Index.Registration.SettingsFiles.Select(added.PathOf))
    ];

    private sealed record AddedExtension(ExtensionIndex Index, string Folder)
    {
        public string PathOf(string file) => Path.GetFullPath(Path.Combine(Folder, file));
    }
}
