using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WpfStudio.Core;
using WpfStudio.Core.Text;

namespace WpfStudio.App.Services;

/// <summary>
/// Checks words against Windows' dictionaries and the user's own list, in spelling.txt of the data folder. A word that any installed
/// variety of English or of Windows' own language knows is right, so "colour" and "color" both are. What a word was found to be is kept, so a file is
/// checked again after an edit without asking about the same words.
/// </summary>
public sealed class SpellChecker(IOptions<StudioPaths> paths, ILogger<SpellChecker>? logger = null)
{
    private readonly ConcurrentDictionary<string, bool> _known = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();
    private IReadOnlyList<ISpellChecker>? _checkers;
    private HashSet<string>? _own;

    private string OwnWordsFile => Path.Combine(paths.Value.DataDirectory, "spelling.txt");

    /// <summary>A word joined the user's list.</summary>
    public event Action? OwnWordsChanged;

    /// <summary>The words of a file that no dictionary knows.</summary>
    public Task<IReadOnlyList<SpelledWord>> FindUnknownAsync(string text, string extension, CancellationToken cancellationToken) => Task.Run<IReadOnlyList<SpelledWord>>(() =>
    {
        var words = SpellableText.Find(text, extension);
        Learn([.. words.Select(word => word.Text).Where(word => !_known.ContainsKey(word)).Distinct(StringComparer.OrdinalIgnoreCase)], cancellationToken);
        return [.. words.Where(word => _known.TryGetValue(word.Text, out bool known) && !known)];
    }, cancellationToken);

    /// <summary>What the word was probably meant to be, the likeliest first.</summary>
    public Task<IReadOnlyList<string>> SuggestAsync(string word) => Task.Run<IReadOnlyList<string>>(() =>
    {
        lock (_gate)
        {
            try
            {
                return [.. Checkers().SelectMany(checker => WindowsSpelling.Strings(checker.Suggest(word))).Distinct(StringComparer.Ordinal).Take(5)];
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException)
            {
                logger?.LogWarning(ex, "Windows could not suggest a spelling");
                return [];
            }
        }
    });

    /// <summary>Adds a word to the user's own list.</summary>
    public async Task AddAsync(string word)
    {
        await Task.Run(() =>
        {
            lock (_gate)
            {
                if (!Own().Add(word)) return;
                Directory.CreateDirectory(paths.Value.DataDirectory);
                File.AppendAllText(OwnWordsFile, word + Environment.NewLine);
            }
        });
        _known[word] = true;
        OwnWordsChanged?.Invoke();
    }

    private void Learn(string[] words, CancellationToken cancellationToken)
    {
        if (words.Length == 0) return;
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var own = Own();
                var unknown = words.Where(word => !own.Contains(word)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var checkers = Checkers();
                // Without a dictionary nothing is known to be wrong.
                if (checkers.Count == 0) unknown.Clear();
                foreach (var checker in checkers)
                {
                    if (unknown.Count == 0) break;
                    unknown.IntersectWith(UnknownTo(checker, [.. unknown]));
                }
                foreach (var word in words) _known[word] = !unknown.Contains(word);
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException or IOException or UnauthorizedAccessException)
            {
                logger?.LogWarning(ex, "The spelling could not be checked");
            }
        }
    }

    /// <summary>Asks about all the words at once: every question goes to another process.</summary>
    private static HashSet<string> UnknownTo(ISpellChecker checker, string[] words)
    {
        var text = new StringBuilder();
        var starts = new Dictionary<int, string>(words.Length);
        foreach (var word in words)
        {
            starts[text.Length] = word;
            // On lines of their own, so none is the first or the next word of a sentence.
            text.Append(word).Append('\n');
        }
        return [.. WindowsSpelling.Errors(checker, text.ToString()).Select(error => starts.GetValueOrDefault(error.Start)).OfType<string>()];
    }

    private IReadOnlyList<ISpellChecker> Checkers() => _checkers ??= WindowsSpelling.Open([.. new[] { "en", CultureInfo.CurrentUICulture.TwoLetterISOLanguageName }.Distinct()]);

    private HashSet<string> Own() => _own ??= new(File.Exists(OwnWordsFile) ? File.ReadAllLines(OwnWordsFile).Select(line => line.Trim()).Where(line => line.Length > 0) : [], StringComparer.OrdinalIgnoreCase);
}
