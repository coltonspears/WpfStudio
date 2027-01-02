using System.IO;
using System.Text.Json;

namespace WpfStudio.Extensions.Host.Settings;

/// <summary>
/// The settings that extensions keep, in one file: named collections of texts.
/// </summary>
/// <param name="path">The file.</param>
public sealed class SettingsFile(string path)
{
    private readonly Lock _gate = new();
    private SortedDictionary<string, SortedDictionary<string, string>>? _collections;

    /// <summary>
    /// Does something with the collections while nobody else does.
    /// </summary>
    /// <typeparam name="T">What comes of it.</typeparam>
    /// <param name="read">What to do. It must not change anything.</param>
    /// <returns>What came of it.</returns>
    public T Read<T>(Func<IReadOnlyDictionary<string, SortedDictionary<string, string>>, T> read)
    {
        lock (_gate)
        {
            return read(Load());
        }
    }

    /// <summary>
    /// Changes the collections and saves them.
    /// </summary>
    /// <param name="change">Changes them, and returns whether it did.</param>
    /// <returns>Whether anything changed.</returns>
    public bool Change(Func<SortedDictionary<string, SortedDictionary<string, string>>, bool> change)
    {
        lock (_gate)
        {
            if (!change(Load()))
            {
                return false;
            }

            Save();

            return true;
        }
    }

    private SortedDictionary<string, SortedDictionary<string, string>> Load()
    {
        if (_collections is not null)
        {
            return _collections;
        }

        _collections = new SortedDictionary<string, SortedDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var saved = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(path)) ?? [];
            foreach (var (name, values) in saved)
            {
                _collections[name] = new SortedDictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            // No file yet, or a damaged one. Extensions then begin with their defaults.
        }

        return _collections;
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        var temporary = path + ".new";
        File.WriteAllText(temporary, JsonSerializer.Serialize(_collections));
        File.Move(temporary, path, overwrite: true);
    }
}
