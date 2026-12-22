using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;

namespace WpfStudio.Workspace.Coverage;

/// <summary>
/// Keeps the last result of each workspace in WpfStudio's data folder, never in the repository: the merged Cobertura XML and a small file
/// with when it ran, by which collector, what was noted and what each file was like then.
/// </summary>
public sealed class CoverageStore(string dataDirectory)
{
    private sealed record Saved(int Version, DateTimeOffset RanAt, string Collector, IReadOnlyList<string> Notes, IReadOnlyList<SavedFile> Files);
    private sealed record SavedFile(string Path, long Length, long LastWriteUtcTicks, ulong TextHash);
    private const int CurrentVersion = 1;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    public string FolderFor(string workspacePath)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(workspacePath).ToUpperInvariant())))[..20];
        return Path.Combine(dataDirectory, "coverage", hash);
    }

    public async Task SaveAsync(string workspacePath, CoverageResult result, IReadOnlyList<string> notes, CancellationToken cancellationToken = default)
    {
        var folder = FolderFor(workspacePath);
        Directory.CreateDirectory(folder);
        using (var xml = new MemoryStream())
        {
            CoverageExport.WriteCobertura(result, xml);
            await WriteAsync(Path.Combine(folder, "coverage.cobertura.xml"), xml.ToArray(), cancellationToken).ConfigureAwait(false);
        }
        var saved = new Saved(CurrentVersion, result.RanAt, result.Collector, notes,
            result.Files.Where(file => file.Stamp is not null).Select(file => new SavedFile(file.Path, file.Stamp!.Length, file.Stamp.LastWriteUtcTicks, file.Stamp.TextHash)).ToArray());
        // Written last: a result whose report is not complete is not read.
        await WriteAsync(Path.Combine(folder, "coverage.json"), JsonSerializer.SerializeToUtf8Bytes(saved, Options), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The workspace's last result and what was noted about it, or null when there is none or it cannot be read.</summary>
    public async Task<(CoverageResult Result, IReadOnlyList<string> Notes)?> LoadAsync(string workspacePath, IEnumerable<string> workspaceFiles, CancellationToken cancellationToken = default)
    {
        var folder = FolderFor(workspacePath);
        var metadata = Path.Combine(folder, "coverage.json");
        var report = Path.Combine(folder, "coverage.cobertura.xml");
        try
        {
            if (!File.Exists(metadata) || !File.Exists(report)) return null;
            Saved? saved;
            await using (var stream = File.OpenRead(metadata)) saved = await JsonSerializer.DeserializeAsync<Saved>(stream, Options, cancellationToken).ConfigureAwait(false);
            if (saved is not { Version: CurrentVersion }) return null;
            var stamps = (saved.Files ?? []).ToDictionary(file => file.Path, file => new FileStamp(file.Length, file.LastWriteUtcTicks, file.TextHash), StringComparer.OrdinalIgnoreCase);
            var read = CoberturaReader.Read(report, cancellationToken);
            var result = CoverageMerger.Merge([read], new CoveragePathMapper(workspaceFiles), saved.Collector, saved.RanAt, path => stamps.GetValueOrDefault(path), cancellationToken);
            return (result, saved.Notes ?? []);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or XmlException)
        {
            return null;
        }
    }

    public void Delete(string workspacePath)
    {
        var folder = FolderFor(workspacePath);
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { } // Read again next time, and replaced by the next run.
    }

    private static async Task WriteAsync(string path, byte[] bytes, CancellationToken cancellationToken)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        await File.WriteAllBytesAsync(temporary, bytes, cancellationToken).ConfigureAwait(false);
        File.Move(temporary, path, overwrite: true);
    }
}
