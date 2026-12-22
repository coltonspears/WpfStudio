using System.Text.Json;
using WpfStudio.Core.IO;

namespace WpfStudio.Core.Git;

/// <summary>
/// The two blame toggles of the editor, kept in a file of their own beside settings.json: the note after the caret's line
/// (on unless turned off) and the blame margin beside every line (off unless turned on).
/// </summary>
public sealed record GitBlameLineSettings
{
    public const string FileName = "git-blame-lines.json";
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public bool ShowCurrentLine { get; init; } = true;
    public bool ShowEveryLine { get; init; }

    /// <summary>The saved toggles; the defaults when there is no file or it cannot be read.</summary>
    public static async Task<GitBlameLineSettings> LoadAsync(string path, CancellationToken token = default)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<GitBlameLineSettings>(await File.ReadAllTextAsync(path, token)) ?? new() : new();
        }
        catch (JsonException)
        {
            return new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    public Task SaveAsync(string path, CancellationToken token = default) => AtomicFile.WriteAsync(path, JsonSerializer.SerializeToUtf8Bytes(this, Indented), token);
}
