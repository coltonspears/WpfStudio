using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensions.Content;
using WpfStudio.Extensions.Grammars.Reading;
using WpfStudio.Extensions.Grammars.Typing;

namespace WpfStudio.Extensions.Grammars;

/// <summary>
/// Reads the languages that extensions bring as soon as an extension starts.
/// </summary>
public sealed class GrammarCatalog : ObservableRecipient, IGrammarCatalog, IRecipient<ExtensionFilesAddedMessage>
{
    private readonly IExtensionFiles _files;
    private readonly HashSet<string> _read = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Grammar> _grammars = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Grammar> _byFileType = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, LanguageRules> _rules = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Creates the catalog.
    /// </summary>
    /// <param name="files">The files of extensions.</param>
    /// <param name="messenger">Tells of new files and of new languages.</param>
    public GrammarCatalog(IExtensionFiles files, IMessenger messenger)
        : base(messenger)
    {
        _files = files;
        IsActive = true;
    }

    /// <inheritdoc/>
    public Grammar? FindFor(string path)
    {
        // "a.blade.php" can be of the type "blade.php", and "Dockerfile" is one itself.
        var type = Path.GetFileName(path);
        while (true)
        {
            if (_byFileType.TryGetValue(type, out var grammar))
            {
                return grammar;
            }

            var dot = type.IndexOf('.', StringComparison.Ordinal);
            if (dot < 0)
            {
                return null;
            }

            type = type[(dot + 1)..];
        }
    }

    /// <inheritdoc/>
    public Grammar? Find(string scope) => _grammars.GetValueOrDefault(scope);

    /// <inheritdoc/>
    public LanguageRules? FindRules(string language) => _rules.GetValueOrDefault(language);

    /// <inheritdoc/>
    public void Receive(ExtensionFilesAddedMessage message)
    {
        var folders = _files.Grammars.Where(_read.Add).ToArray();
        var languages = _files.LanguageFiles.Where(language => _read.Add($"{language.Language}|{language.File}")).ToArray();
        if (folders.Length + languages.Length > 0)
        {
            _ = ReadAsync(folders, languages);
        }
    }

    private async Task ReadAsync(IReadOnlyList<string> folders, IReadOnlyList<LanguageFile> languages)
    {
        var found = await Task.Run(() => Read(folders, languages));
        foreach (var grammar in found.Grammars)
        {
            _grammars.TryAdd(grammar.Scope, grammar);
            foreach (var type in grammar.FileTypes)
            {
                _byFileType.TryAdd(type, grammar);
            }
        }

        foreach (var named in found.Rules)
        {
            _rules.TryAdd(named.Key, named.Value);
        }

        Messenger.Send(new FileTypesChangedMessage());
    }

    private static FoundLanguages Read(IReadOnlyList<string> folders, IReadOnlyList<LanguageFile> languages)
    {
        var grammars = folders
            .SelectMany(GrammarFile.FindAll)
            .Select(GrammarFile.Read)
            .Select(file => file is null ? null : GrammarReader.Read(file))
            .OfType<Grammar>()
            .ToArray();
        var rules = new Dictionary<string, LanguageRules>(StringComparer.OrdinalIgnoreCase);
        foreach (var language in languages)
        {
            if (GrammarFile.Read(language.File) is { } file)
            {
                rules.TryAdd(language.Language, LanguageRulesReader.Read(file));
            }
        }

        return new FoundLanguages(grammars, rules);
    }

    private sealed record FoundLanguages(IReadOnlyList<Grammar> Grammars, IReadOnlyDictionary<string, LanguageRules> Rules);
}
