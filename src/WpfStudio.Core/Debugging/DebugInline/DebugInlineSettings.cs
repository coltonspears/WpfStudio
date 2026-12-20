using System.Text.Json;
using WpfStudio.Core.IO;

namespace WpfStudio.Core.Debugging.DebugInline;

/// <summary>
/// Whether the editor shows variables' values at the end of lines while the debugger is stopped (on unless turned off), kept in a
/// file of its own beside settings.json.
/// </summary>
public sealed record DebugInlineSettings
{
    public const string FileName = "debug-inline-values.json";
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public bool ShowValues { get; init; } = true;

    /// <summary>The saved setting; the default when there is no file or it cannot be read.</summary>
    public static async Task<DebugInlineSettings> LoadAsync(string path, CancellationToken token = default)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<DebugInlineSettings>(await File.ReadAllTextAsync(path, token)) ?? new() : new();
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
