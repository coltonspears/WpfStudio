using WpfStudio.Core;

namespace WpfStudio.Workspace.Testing;

/// <summary>
/// The playlists a workspace's Tests pane showed, so that one opened from outside the solution's folder is offered again. Kept per
/// workspace in the WpfStudio profile, beside the workspace's test run setup, never in the repository: one file per workspace, named by
/// a hash of its path. Files that are gone are forgotten when the list is read.
/// </summary>
public sealed class TestPlaylistStore(string directory)
{
    /// <summary>Enough for the few a person keeps going back to.</summary>
    public const int MaximumRemembered = 20;
    private readonly WorkspaceStateStore<string> _files = new("test-playlists", directory);

    /// <summary>The playlists remembered for <paramref name="workspacePath"/> that are still on disk, the latest first. Reads the disk.</summary>
    public async Task<IReadOnlyList<string>> LoadAsync(string workspacePath, CancellationToken cancellationToken = default) =>
        [.. (await _files.LoadAsync(workspacePath, cancellationToken).ConfigureAwait(false))
            .Where(path => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && File.Exists(path)).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Puts <paramref name="path"/> first among the remembered playlists, and returns them.</summary>
    public async Task<IReadOnlyList<string>> RememberAsync(string workspacePath, string path, CancellationToken cancellationToken = default)
    {
        var known = await LoadAsync(workspacePath, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<string> remembered = [path, .. known.Where(other => !string.Equals(other, path, StringComparison.OrdinalIgnoreCase)).Take(MaximumRemembered - 1)];
        await _files.SaveAsync(workspacePath, remembered, cancellationToken).ConfigureAwait(false);
        return remembered;
    }
}
