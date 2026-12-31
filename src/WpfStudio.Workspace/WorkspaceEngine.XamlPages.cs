using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;
using WpfStudio.Core.IO;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.Workspace;

public sealed partial class WorkspaceEngine
{
    private void SetAuthoredSolution(Solution solution)
    {
        _pages.Authored = solution;
        CurrentSolution = solution;
        _pages.Invalidate();
    }

    private (ProjectId Project, string Path)[] PageProjectionInventory() => _ownership.Resources
        .SelectMany(pair => pair.Value.Items.Where(item => item.Kind == "Page")
            .Select(item => (pair.Key, Path.GetFullPath(item.Path))))
        .Distinct().ToArray();

    private async Task<bool> RefreshPageProjectionSourcesAsync(IReadOnlyList<string>? paths, CancellationToken token)
    {
        (string Path, string? OldText, string? OldStatus)[] selected;
        Solution? original;
        long epoch;
        Dictionary<string, (FileChangeStamp Stamp, string Text)> stamps;
        lock (_gate)
        {
            original = _pages.Authored;
            if (original is null) return false;
            stamps = new(_pages.Stamps, StringComparer.OrdinalIgnoreCase);
            epoch = _pages.Epoch;
            var requested = paths?.Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            selected = PageProjectionInventory().Select(item => item.Path).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(path => !_documents.IsOpen(path) && (requested is null || requested.Contains(path)))
                .Select(path => (path, _pages.Texts.GetValueOrDefault(path), _pages.ReadStatuses.GetValueOrDefault(path))).ToArray();
        }
        var reads = new Dictionary<string, DiskText>(StringComparer.OrdinalIgnoreCase);
        var readStamps = new Dictionary<string, FileChangeStamp>(StringComparer.OrdinalIgnoreCase);
        long characters = 0;
        foreach (var item in selected)
        {
            token.ThrowIfCancellationRequested();
            // As for C# files: taken before the read, and a page named in the request is read whatever its stamp says.
            var takenUtc = DateTime.UtcNow;
            var stamp = FileChangeStamp.Of(item.Path);
            if (paths is null && item.OldStatus is null && item.OldText is not null && stamp is { } current
                && stamps.TryGetValue(item.Path, out var known) && known.Stamp == current && ReferenceEquals(known.Text, item.OldText))
            {
                characters += item.OldText.Length;
                continue;
            }
            var read = characters >= 16_000_000 ? new DiskText(null, "TooLarge", "Current XAML fields exceed the workspace source budget.")
                : await ReadBoundedTextAsync(item.Path, 1_000_000, token).ConfigureAwait(false);
            characters += read.Text?.Length ?? 0;
            reads.Add(item.Path, read);
            if (read.Text is not null && stamp is { } taken && taken.IsSettled(takenUtc)) readStamps[item.Path] = taken;
        }
        lock (_gate)
        {
            if (!ReferenceEquals(original, _pages.Authored) || epoch != _pages.Epoch) return false;
            bool changed = false;
            foreach (var item in selected)
            {
                if (_documents.IsOpen(item.Path) || !reads.TryGetValue(item.Path, out var read)) continue;
                string text = read.Text ?? "";
                string? status = read.Text is null ? read.Status ?? "The page source is unavailable for current XAML fields." : null;
                changed |= item.OldText != text || item.OldStatus != status;
                _pages.Texts[item.Path] = text;
                if (readStamps.TryGetValue(item.Path, out var stamp)) _pages.Stamps[item.Path] = (stamp, text);
                else _pages.Stamps.Remove(item.Path);
                if (status is null) _pages.ReadStatuses.Remove(item.Path);
                else _pages.ReadStatuses[item.Path] = status;
            }
            if (changed)
            {
                _pages.Invalidate();
                SemanticsChanged();
            }
            return changed;
        }
    }

    /// <summary>
    /// Whether this project's files can be answered for before the pages are worked out for the first time, which compiles every project
    /// that has some. Only then: later on, it is these requests that keep the pages up to date with the edits.
    /// </summary>
    private bool CanAnswerBeforePages(Project project) => _pages.Pending && _pages.Result is null && !UsesPages(project);

    private Task EnsurePagesForAsync(Project project, CancellationToken token)
    {
        lock (_gate)
            if (CanAnswerBeforePages(project)) return Task.CompletedTask;
        return EnsurePageProjectionAsync(token);
    }

    /// <summary>Whether a project has XAML pages, or uses one that has.</summary>
    private bool UsesPages(Project project) => UsesPages(project, ProjectsWithPages());

    private static bool UsesPages(Project project, HashSet<ProjectId> withPages) => withPages.Contains(project.Id)
        || project.Solution.GetProjectDependencyGraph().GetProjectsThatThisProjectTransitivelyDependsOn(project.Id).Any(withPages.Contains);

    private HashSet<ProjectId> ProjectsWithPages() => PageProjectionInventory().Select(item => item.Project).ToHashSet();

    /// <summary>Whether what was just worked out for a document still holds. Without pages in its project, publishing them changed nothing for it.</summary>
    private bool IsCurrent(Document document)
    {
        var solution = document.Project.Solution;
        return !_pages.Pending && ReferenceEquals(solution, CurrentSolution) || ReferenceEquals(solution, _pages.Authored) && !UsesPages(document.Project);
    }

    private async Task EnsurePageProjectionAsync(CancellationToken token)
    {
        lock (_gate) if (!_pages.Pending || _pages.Authored is null) return;
        await _pages.BuildGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            while (true)
            {
                Solution authored;
                long epoch;
                XamlPageProjectionInput[] inputs;
                XamlPageSemanticProjectionResult? previous;
                lock (_gate)
                {
                    if (!_pages.Pending || _pages.Authored is null) return;
                    authored = _pages.Authored;
                    epoch = _pages.Epoch;
                    previous = ReferenceEquals(_pages.ResultAuthored, authored) ? _pages.Result : null;
                    inputs = PageProjectionInventory().Select(item => new XamlPageProjectionInput(item.Project, item.Path,
                        _documents.Text(item.Path) ?? _pages.Texts.GetValueOrDefault(item.Path) ?? "")).ToArray();
                }
                // The usual edit to a page changes nothing it declares, and then the last result stands for all but that page's text.
                var result = (previous is null ? null : await XamlPageSemanticProjection.TryUpdateAsync(previous, inputs, token).ConfigureAwait(false))
                    ?? await XamlPageSemanticProjection.BuildAsync(authored, inputs, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                lock (_gate)
                {
                    if (!ReferenceEquals(authored, _pages.Authored) || epoch != _pages.Epoch) continue;
                    _pages.Published(result, authored);
                    CurrentSolution = result.Solution;
                    foreach (var page in result.Pages)
                    {
                        string? status = JoinResourceStatus(page.Status, _pages.ReadStatuses.GetValueOrDefault(page.Input.Path));
                        if (status is not null) _pages.NameStatuses[page.Input.Path] = status;
                    }
                    PagesPublished(result);
                    SemanticsChanged();
                    return;
                }
            }
        }
        finally { _pages.BuildGate.Release(); }
    }

    private async Task<DocumentUpdateResult> UpdateXamlProjectionDocumentAsync(UpdateDocumentRequest request, CancellationToken token)
    {
        string path = Path.GetFullPath(request.Path);
        bool changed, wasPending;
        long declared;
        lock (_gate)
        {
            wasPending = _pages.Pending;
            declared = _pages.Declared;
            if (!_ownership.Owners.ContainsKey(path)) return new(false, request.Version, []);
            if (_documents.OpenVersion(path) is { } version)
            {
                if (version > request.Version) return new(false, version, []);
                if (version == request.Version && _documents.Text(path) != request.Text)
                    throw new InvalidOperationException("A document version cannot identify different text. Increment its version before updating.");
            }
            // Opening an unchanged page registers a buffer version, but the
            // loaded disk text already established these compiler fields.
            // Rebuilding here needlessly invalidates concurrent hover/F12.
            string? previousText = _documents.Text(path) ?? _pages.Texts.GetValueOrDefault(path);
            bool clearedReadStatus = _pages.ReadStatuses.Remove(path);
            changed = previousText != request.Text || clearedReadStatus;
            if (changed)
            {
                _pages.Invalidate();
                SemanticsChanged();
            }
            _documents.Set(path, request.Version, request.Text);
            // What this page declares is in place, or being worked out for whoever needs it. The edits of every other tab wait their turn behind this one.
            if (!changed && !request.Analyze) return new(true, request.Version, [], DeclarationsChanged: false, TextChanged: false);
        }
        await EnsurePageProjectionAsync(token).ConfigureAwait(false);
        lock (_gate)
            return new(_documents.Version(path) == request.Version && _documents.Text(path) == request.Text,
                _documents.Version(path), [], DeclarationsChanged: changed && (wasPending || _pages.Declared != declared), TextChanged: changed);
    }

    private async Task<bool> CloseXamlProjectionDocumentAsync(string path, CancellationToken token)
    {
        long epoch, declared;
        long? version;
        string? text;
        bool unchanged, wasPending;
        lock (_gate)
        {
            epoch = _pages.LoadEpoch;
            version = _documents.OpenVersion(path);
            text = _documents.Text(path);
        }
        var read = await ReadBoundedTextAsync(path, 1_000_000, token).ConfigureAwait(false);
        lock (_gate)
        {
            if (epoch != _pages.LoadEpoch || _documents.OpenVersion(path) != version || _documents.Text(path) != text) return true;
            // A page closed with the text it was saved with declares what it declared before, as when an unchanged page is opened:
            // rebuilding the projection of every page for it would only delay the close and whatever waits behind it.
            unchanged = read.Text is not null && read.Text == (text ?? _pages.Texts.GetValueOrDefault(path)) && !_pages.ReadStatuses.ContainsKey(path);
            wasPending = _pages.Pending;
            declared = _pages.Declared;
            _documents.Remove(path);
            _pages.Texts[path] = read.Text ?? "";
            if (read.Text is null) _pages.ReadStatuses[path] = read.Status ?? "Saved XAML is unavailable.";
            else _pages.ReadStatuses.Remove(path);
            if (!unchanged) _pages.Invalidate();
            SemanticRevision++;
        }
        await EnsurePageProjectionAsync(token).ConfigureAwait(false);
        lock (_gate) return !unchanged && (wasPending || _pages.Declared != declared);
    }
}
