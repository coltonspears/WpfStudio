using System.Text.Json;
using System.Text.Json.Serialization;
using WpfStudio.Core.IO;

namespace WpfStudio.Core.Keymap;

/// <summary>What was read from keymap.json: the user's changes, and a sentence for the user when the file could not be read whole.</summary>
public sealed record KeymapLoadResult(IReadOnlyDictionary<string, IReadOnlyList<Shortcut>> Overrides, string? Problem = null);

/// <summary>
/// keymap.json in the data folder: only the commands whose shortcuts the user changed, each with its whole list
/// (an empty list removes a command's shortcuts). Written in one step, like the other stores. A damaged file is not
/// fatal: the defaults are used, the reason is reported, and the file is kept as keymap.json.bak before the next save
/// replaces it.
/// </summary>
public sealed class KeymapStore
{
    public const string FileName = "keymap.json";
    // Relaxed escaping keeps "Ctrl+K" readable for someone editing the file by hand; it is never embedded in HTML.
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly string _path;
    private bool _damaged;

    public KeymapStore(string directory) => _path = Path.Combine(directory, FileName);
    public string FilePath => _path;

    private sealed class KeymapFile
    {
        [JsonPropertyName("version")]
        public int Version { get; set; } = 1;

        [JsonPropertyName("shortcuts")]
        public Dictionary<string, List<string>>? Shortcuts { get; set; }
    }

    public async Task<KeymapLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        _damaged = false;
        KeymapFile? file;
        try
        {
            if (!File.Exists(_path)) return new(new Dictionary<string, IReadOnlyList<Shortcut>>());
            file = JsonSerializer.Deserialize<KeymapFile>(await File.ReadAllTextAsync(_path, cancellationToken).ConfigureAwait(false), Options);
        }
        catch (JsonException exception)
        {
            _damaged = true;
            return new(new Dictionary<string, IReadOnlyList<Shortcut>>(), $"{FileName} in the data folder could not be read ({exception.Message}). The default shortcuts are in use; changing a shortcut keeps the old file as {FileName}.bak.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new(new Dictionary<string, IReadOnlyList<Shortcut>>(), $"{FileName} in the data folder could not be opened ({exception.Message}). The default shortcuts are in use.");
        }
        var overrides = new Dictionary<string, IReadOnlyList<Shortcut>>(StringComparer.Ordinal);
        var skipped = new List<string>();
        foreach (var (id, texts) in file?.Shortcuts ?? [])
        {
            if (string.IsNullOrWhiteSpace(id)) continue;
            var shortcuts = new List<Shortcut>();
            foreach (var text in texts ?? [])
            {
                if (Shortcut.Parse(text) is { } shortcut && shortcut.Problem() is null) shortcuts.Add(shortcut);
                else skipped.Add($"\"{text}\" for {id}");
            }
            overrides[id] = shortcuts;
        }
        if (skipped.Count == 0) return new(overrides);
        return new(overrides, $"{FileName} has shortcuts that could not be read, so they were left out: {string.Join(", ", skipped.Take(3))}{(skipped.Count > 3 ? $" and {skipped.Count - 3} more" : "")}.");
    }

    public async Task SaveAsync(IReadOnlyDictionary<string, IReadOnlyList<Shortcut>> overrides, CancellationToken cancellationToken = default)
    {
        if (_damaged && File.Exists(_path))
        {
            File.Copy(_path, _path + ".bak", overwrite: true);
            _damaged = false;
        }
        var file = new KeymapFile { Shortcuts = overrides.OrderBy(pair => pair.Key, StringComparer.Ordinal).ToDictionary(pair => pair.Key, pair => pair.Value.Select(shortcut => shortcut.ToString()).ToList(), StringComparer.Ordinal) };
        await AtomicFile.WriteAsync(_path, JsonSerializer.SerializeToUtf8Bytes(file, Options), cancellationToken).ConfigureAwait(false);
    }
}
