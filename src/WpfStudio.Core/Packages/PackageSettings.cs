using System.Text.Json;
using WpfStudio.Core.IO;

namespace WpfStudio.Core.Packages;

/// <summary>The NuGet pane's own settings, kept in <c>packages.json</c> beside settings.json.</summary>
public sealed record PackageSettings
{
    /// <summary>Check the solution for vulnerable packages once after it opens. Off by default: the check contacts the package sources.</summary>
    public bool CheckVulnerabilitiesOnOpen { get; init; }
    /// <summary>The Browse source chosen last in each workspace (by its path): a source's name, or All sources. Never an address or a credential.</summary>
    public IReadOnlyDictionary<string, string>? SourceByWorkspace { get; init; }
}

public sealed class PackageSettingsStore(string directory)
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private readonly string _path = Path.Combine(directory, "packages.json");

    public async Task<PackageSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return File.Exists(_path) ? JsonSerializer.Deserialize<PackageSettings>(await File.ReadAllTextAsync(_path, cancellationToken).ConfigureAwait(false)) ?? new() : new();
        }
        // A damaged or locked file reads as the defaults, which never contact anything on their own.
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    public Task SaveAsync(PackageSettings settings, CancellationToken cancellationToken = default) =>
        AtomicFile.WriteAsync(_path, JsonSerializer.SerializeToUtf8Bytes(settings, Indented), cancellationToken);
}
