using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Documents;
using WpfStudio.App.Features.Extensions.Languages;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensions.Content;
using WpfStudio.Extensions.Grammars;
using WpfStudio.Extensions.Installed;
using WpfStudio.Extensions.Themes;

namespace WpfStudio.Shell.Tests.Languages;

/// <summary>
/// The files of an extension with a small language, known to the window for as long as this lives.
/// </summary>
internal sealed class GrammarFiles : IExtensionFiles, IDisposable
{
    private const string Grammar = """
        {
          "name": "Small", "scopeName": "source.small", "fileTypes": ["small"],
          "patterns": [
            { "begin": "/\\*", "end": "\\*/", "name": "comment.block" },
            { "begin": "\"", "end": "\"", "name": "string.quoted", "endCaptures": { "0": { "name": "punctuation.definition.string.end" } } },
            { "match": "\\b(let|if)\\b", "name": "keyword.control" }, { "match": "\\d+", "name": "constant.numeric" }, { "match": "=", "name": "keyword.operator" }
          ]
        }
        """;

    private const string Configuration = """
        {
          "comments": { "lineComment": "//", "blockComment": ["/*", "*/"] }, "brackets": [["{", "}"]],
          "autoClosingPairs": [["{", "}"], { "open": "\"", "close": "\"", "notIn": ["comment"] }], "surroundingPairs": [["\"", "\""]]
        }
        """;

    private readonly string _folder = Directory.CreateTempSubdirectory("wpfstudio-grammar-").FullName;

    private GrammarFiles()
    {
        File.WriteAllText(Path.Combine(_folder, "small.tmLanguage.json"), Grammar);
        File.WriteAllText(Path.Combine(_folder, "small.configuration"), Configuration);
        Catalog = new GrammarCatalog(this, Messenger);
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> Grammars => [_folder];

    /// <inheritdoc/>
    public IReadOnlyList<LanguageFile> LanguageFiles => [new("source.small", Path.Combine(_folder, "small.configuration"))];

    /// <inheritdoc/>
    public IReadOnlyList<SnippetFolder> Snippets => [];

    public IReadOnlyList<string> Analyzers => [];

    public IReadOnlyList<ExtensionTheme> Themes => [];

    /// <summary>
    /// Tells of the language.
    /// </summary>
    public WeakReferenceMessenger Messenger { get; } = new();

    /// <summary>
    /// The language.
    /// </summary>
    public GrammarCatalog Catalog { get; }

    /// <summary>
    /// Makes the window know the language's files.
    /// </summary>
    public static async Task<GrammarFiles> OfferAsync()
    {
        var files = new GrammarFiles();
        var read = new TaskCompletionSource();
        files.Messenger.Register<FileTypesChangedMessage>(read, (_, _) => read.SetResult());
        files.Messenger.Send(new ExtensionFilesAddedMessage());
        await read.Task.WaitAsync(TimeSpan.FromSeconds(10));
        FileTypes.Others = new OfferedFileTypes(files.Catalog, []);

        return files;
    }

    /// <inheritdoc/>
    public void Add(ExtensionIndex extension, string folder) => throw new NotSupportedException();

    /// <inheritdoc/>
    public IReadOnlyList<string> SettingsOf(string extension) => [];

    /// <inheritdoc/>
    public void Dispose()
    {
        FileTypes.Others = null;
        Directory.Delete(_folder, recursive: true);
    }
}
