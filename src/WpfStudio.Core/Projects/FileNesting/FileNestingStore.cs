using System.Text.Json;
using System.Text.Json.Serialization;
using WpfStudio.Core.IO;

namespace WpfStudio.Core.Projects.FileNesting;

/// <summary>
/// Keeps the file nesting the user chose in <c>file-nesting.json</c> beside the other settings. settings.json holds
/// only whether nesting is on, which cannot say which of the two ways of nesting was chosen.
/// </summary>
public sealed class FileNestingStore(string directory)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private readonly string _path = Path.Combine(directory, "file-nesting.json");

    /// <summary>The mode saved last; null when none was saved or the file cannot be read, which leaves the default in place.</summary>
    public FileNestingMode? Read()
    {
        try
        {
            if (!File.Exists(_path)) return null;
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(_path), Options);
            return saved is not null && Enum.IsDefined(saved.Mode) ? saved.Mode : null;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public Task SaveAsync(FileNestingMode mode, CancellationToken cancellationToken = default) =>
        AtomicFile.WriteAsync(_path, JsonSerializer.SerializeToUtf8Bytes(new Saved(mode), Options), cancellationToken);

    private sealed record Saved(FileNestingMode Mode);
}
