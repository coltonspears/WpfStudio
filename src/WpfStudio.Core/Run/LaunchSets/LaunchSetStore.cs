using System.Text.Json;
using System.Text.Json.Serialization;
using WpfStudio.Core.IO;

namespace WpfStudio.Core.Run.LaunchSets;

/// <summary>
/// Keeps each workspace's launch sets in <c>launch-sets.json</c> in the WpfStudio profile, beside <c>settings.json</c>, which
/// remembers the workspace's startup project. The repository is left alone, as Visual Studio keeps its own choice in the
/// hidden .vs folder. Each write reads the file again and replaces only this workspace's part, all in one atomic step.
/// </summary>
public sealed class LaunchSetStore(string directory)
{
    public const string FileName = "launch-sets.json";
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public string FilePath { get; } = Path.Combine(directory, FileName);

    /// <summary>The sets kept for <paramref name="workspacePath"/>; empty when there are none or the file cannot be read.</summary>
    public async Task<LaunchSetDocument> LoadAsync(string workspacePath, CancellationToken cancellationToken = default)
    {
        var file = await ReadAsync(cancellationToken).ConfigureAwait(false);
        return file.Workspaces.TryGetValue(Key(workspacePath), out var document) ? Clean(document) : LaunchSetDocument.Empty;
    }

    public async Task SaveAsync(string workspacePath, LaunchSetDocument document, CancellationToken cancellationToken = default)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Another window may have written another workspace's sets since this one read the file.
            var file = await ReadAsync(cancellationToken).ConfigureAwait(false);
            var workspaces = new Dictionary<string, LaunchSetDocument>(file.Workspaces, StringComparer.OrdinalIgnoreCase);
            if (document.Sets.Count == 0 && document.Chosen is null) workspaces.Remove(Key(workspacePath));
            else workspaces[Key(workspacePath)] = Clean(document);
            await AtomicFile.WriteAsync(FilePath, JsonSerializer.SerializeToUtf8Bytes(new LaunchSetFile(1, workspaces), Options), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private static string Key(string workspacePath) => Path.GetFullPath(workspacePath);

    private async Task<LaunchSetFile> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (!File.Exists(FilePath)) return LaunchSetFile.Empty;
            await using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous);
            var file = await JsonSerializer.DeserializeAsync<LaunchSetFile>(stream, Options, cancellationToken).ConfigureAwait(false);
            return file?.Workspaces is null ? LaunchSetFile.Empty : new(file.Version, new(file.Workspaces.Where(pair => pair.Value is not null), StringComparer.OrdinalIgnoreCase));
        }
        catch (JsonException)
        {
            return LaunchSetFile.Empty;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return LaunchSetFile.Empty;
        }
    }

    /// <summary>Drops what a hand edit can leave behind: sets without a name, null lists, a chosen name that no set has.</summary>
    private static LaunchSetDocument Clean(LaunchSetDocument document)
    {
        var sets = (document.Sets ?? []).Where(set => set is not null && !string.IsNullOrWhiteSpace(set.Name))
            .Select(set => set with { Name = set.Name.Trim(), Entries = (set.Entries ?? []).Where(entry => entry is not null && !string.IsNullOrWhiteSpace(entry.Project)).ToArray() })
            .DistinctBy(set => set.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        return new LaunchSetDocument(sets).Choose(document.Chosen);
    }

    private sealed record LaunchSetFile(int Version, Dictionary<string, LaunchSetDocument> Workspaces)
    {
        public static LaunchSetFile Empty => new(1, new(StringComparer.OrdinalIgnoreCase));
    }
}
