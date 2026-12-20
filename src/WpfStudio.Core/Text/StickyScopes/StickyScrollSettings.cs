using System.Text.Json;
using WpfStudio.Core.IO;

namespace WpfStudio.Core.Text.StickyScopes;

/// <summary>Sticky scroll as saved: whether editors pin the headers of the scopes in view, and at most how many lines.</summary>
public sealed record StickyScrollSettings
{
    public bool Enabled { get; init; } = true;
    public int MaximumLines { get; init; } = StickyScopeList.DefaultRows;

    /// <summary>The same settings with values a hand-edited file may hold brought into range.</summary>
    public StickyScrollSettings Normalized() => this with { MaximumLines = Math.Clamp(MaximumLines, 1, StickyScopeList.MaximumRows) };
}

/// <summary>
/// Keeps <see cref="StickyScrollSettings"/> in sticky-scroll.json beside settings.json. A file of its own, so the feature adds
/// nothing to what the shell writes into settings.json; a missing or unreadable file reads as the defaults.
/// </summary>
public sealed class StickyScrollSettingsStore(string directory)
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public string Path { get; } = System.IO.Path.Combine(directory, "sticky-scroll.json");

    public async Task<StickyScrollSettings> LoadAsync(CancellationToken token = default)
    {
        try
        {
            if (!File.Exists(Path)) return new();
            return (JsonSerializer.Deserialize<StickyScrollSettings>(await File.ReadAllTextAsync(Path, token).ConfigureAwait(false)) ?? new()).Normalized();
        }
        catch (JsonException)
        {
            return new();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    public Task SaveAsync(StickyScrollSettings settings, CancellationToken token = default) =>
        AtomicFile.WriteAsync(Path, JsonSerializer.SerializeToUtf8Bytes(settings.Normalized(), Indented), token);
}
