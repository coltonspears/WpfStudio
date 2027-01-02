using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensions.Content;
using WpfStudio.Extensions.Grammars;
using WpfStudio.Extensions.Installed;
using WpfStudio.Extensions.Themes;

namespace WpfStudio.Extensions.Tests.Grammars;

/// <summary>
/// The grammars of all extensions together.
/// </summary>
public sealed class CatalogTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wpfstudio-catalog-").FullName;
    private readonly WeakReferenceMessenger _messenger = new();

    [Fact]
    public async Task GrammarsAndRulesAreFound()
    {
        Write("a.tmLanguage.json", """{ "name": "Toy", "scopeName": "source.toy", "fileTypes": ["toy"], "patterns": [] }""");
        Write("toy.json", """{ "comments": { "lineComment": "#" } }""");
        var catalog = await ReadAsync(new LanguageFile("source.toy", Path.Combine(_folder, "toy.json")));

        Assert.Equal("Toy", catalog.FindFor("C:/x/A.TOY")?.Name);
        Assert.Null(catalog.FindFor("C:/x/a.other"));
        Assert.Equal("source.toy", catalog.Find("source.toy")?.Scope);
        Assert.Equal("#", catalog.FindRules("source.toy")?.LineComment);
    }

    [Fact]
    public async Task DamagedFilesLeaveTheOthers()
    {
        Write("a.tmLanguage.json", "{ no");
        Write("b.tmLanguage.json", """{ "name": "Toy", "scopeName": "source.toy", "fileTypes": ["toy"], "patterns": [] }""");
        var catalog = await ReadAsync(new LanguageFile("source.toy", Path.Combine(_folder, "missing.json")));

        Assert.Equal("Toy", catalog.FindFor("a.toy")?.Name);
        Assert.Null(catalog.FindRules("source.toy"));
    }

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Write(string name, string text) => File.WriteAllText(Path.Combine(_folder, name), text);

    private async Task<GrammarCatalog> ReadAsync(LanguageFile rules)
    {
        var catalog = new GrammarCatalog(new Files([_folder], [rules]), _messenger);
        var read = new TaskCompletionSource();
        _messenger.Register<FileTypesChangedMessage>(read, (_, _) => read.TrySetResult());
        _messenger.Send(new ExtensionFilesAddedMessage());
        await read.Task.WaitAsync(TimeSpan.FromSeconds(10));

        return catalog;
    }

    private sealed class Files(IReadOnlyList<string> grammars, IReadOnlyList<LanguageFile> rules) : IExtensionFiles
    {
        public IReadOnlyList<string> Grammars => grammars;

        public IReadOnlyList<LanguageFile> LanguageFiles => rules;

        public IReadOnlyList<SnippetFolder> Snippets => [];

        public IReadOnlyList<string> Analyzers => [];

        public IReadOnlyList<ExtensionTheme> Themes => [];

        public void Add(ExtensionIndex extension, string folder) => throw new NotSupportedException();

        public IReadOnlyList<string> SettingsOf(string extension) => [];
    }
}
