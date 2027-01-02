using WpfStudio.Extensions.Installed;
using WpfStudio.Extensions.Themes;

namespace WpfStudio.Extensions.Content;

/// <summary>
/// The files without code that running extensions bring.
/// </summary>
public interface IExtensionFiles
{
    /// <summary>
    /// Every library with Roslyn analyzers, code fixes or refactorings.
    /// </summary>
    IReadOnlyList<string> Analyzers { get; }

    /// <summary>
    /// Every color theme.
    /// </summary>
    IReadOnlyList<ExtensionTheme> Themes { get; }

    /// <summary>
    /// Every folder with grammars, which say how languages are colored.
    /// </summary>
    IReadOnlyList<string> Grammars { get; }

    /// <summary>
    /// What is known about how languages are typed.
    /// </summary>
    IReadOnlyList<LanguageFile> LanguageFiles { get; }

    /// <summary>
    /// Every folder with snippets, and the language they are for.
    /// </summary>
    IReadOnlyList<SnippetFolder> Snippets { get; }

    /// <summary>
    /// Takes over the files of an extension that starts. An <see cref="ExtensionFilesAddedMessage"/> follows.
    /// </summary>
    /// <param name="extension">What the extension contains.</param>
    /// <param name="folder">The folder it is unpacked in.</param>
    void Add(ExtensionIndex extension, string folder);

    /// <summary>
    /// The files with the settings that an extension has at first.
    /// </summary>
    /// <param name="extension">The extension's id.</param>
    IReadOnlyList<string> SettingsOf(string extension);
}
