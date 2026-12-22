using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using WpfStudio.Contracts;
using WpfStudio.Core.Imaging.SnapshotCompare;
using WpfStudio.Core.Wpf;

namespace WpfStudio.App.Features.Snapshots;

/// <summary>
/// One view in one scenario, checked against its approved snapshot. <see cref="Source"/> is null when the view or its
/// scenario no longer exists, so there was nothing to render; <see cref="CurrentPng"/> is null when the render failed.
/// </summary>
public sealed record ViewSnapshotCheck(ViewSnapshotProject Project, string View, string Scenario, SnapshotStore Store, SnapshotEntry? Entry,
    SnapshotOutcome Outcome, ViewSnapshotSource? Source = null, byte[]? CurrentPng = null)
{
    public SnapshotStatus Status => Outcome.Status;
    /// <summary>Only a picture that was rendered can be approved, and an unchanged one needs no approval.</summary>
    public bool CanApprove => Source is not null && CurrentPng is not null && Status is SnapshotStatus.Changed or SnapshotStatus.New or SnapshotStatus.Missing;
}

/// <summary>
/// Renders views, compares them with their approved snapshots and approves new ones. Holds no UI: every method may
/// run off the UI thread, and pictures are decoded and compared on the thread pool.
/// </summary>
public sealed class ViewSnapshotService(IViewSnapshotHost host, Func<IViewSnapshotRenderer> renderers)
{
    private readonly ConcurrentDictionary<string, SnapshotStore> _stores = new(StringComparer.OrdinalIgnoreCase);
    private long _version;

    public SnapshotCompareOptions Options { get; set; } = SnapshotCompareOptions.Default;
    /// <summary>Where snapshots are kept for the open workspace.</summary>
    public SnapshotLocation Location { get; set; } = SnapshotLocation.ProjectFolder;
    /// <summary>How many views Compare all renders at once, each in its own preview process.</summary>
    public int MaxConcurrentRenders { get; set; } = 2;

    /// <summary>The store for a project's snapshots where they are kept now. One store per folder, so approvals to it are written one at a time.</summary>
    public SnapshotStore StoreFor(ViewSnapshotProject project)
    {
        string folder = SnapshotFolders.Resolve(Location, project.Directory, host.SolutionDirectory, host.DataDirectory, host.WorkspacePath);
        return _stores.GetOrAdd(Path.GetFullPath(folder), static path => new SnapshotStore(path));
    }

    public IViewSnapshotRenderer CreateRenderer() => renderers();

    /// <summary>
    /// Renders <paramref name="source"/> and compares it with the approved snapshot for its view and scenario. With
    /// <paramref name="asApproved"/> the view is rendered with the settings it was approved with, not the source's.
    /// </summary>
    public async Task<ViewSnapshotCheck> CheckAsync(ViewSnapshotSource source, IViewSnapshotRenderer renderer, bool asApproved, CancellationToken token)
    {
        var store = StoreFor(source.Project);
        string view = source.View, scenario = source.Settings.Scenario;
        SnapshotEntry? entry;
        try
        {
            entry = (await store.LoadAsync(token).ConfigureAwait(false)).Find(view, scenario);
        }
        catch (InvalidDataException exception)
        {
            return new(source.Project, view, scenario, store, null, new(SnapshotStatus.Failed, exception.Message), source);
        }
        if (asApproved && entry is not null) source = source with { Settings = entry.Settings };
        return await RenderAndCompareAsync(source, store, entry, renderer, token).ConfigureAwait(false);
    }

    private async Task<ViewSnapshotCheck> RenderAndCompareAsync(ViewSnapshotSource source, SnapshotStore store, SnapshotEntry? entry, IViewSnapshotRenderer renderer, CancellationToken token)
    {
        string view = source.View, scenario = source.Settings.Scenario;
        ViewSnapshotCheck Result(SnapshotOutcome outcome, byte[]? png = null) => new(source.Project, view, scenario, store, entry, outcome, source, png);
        if (source.Scenario?.ViewFactory is not null && source.Settings.Mode != PreviewMode.Compiled)
            return Result(new(SnapshotStatus.Failed, "This scenario creates a view, which only Compiled mode can render."));

        PreviewReferenceSet? references = null;
        if (source.Project.ResolveReferences is { } resolve)
        {
            try
            {
                references = await resolve(token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                references = new([], [], [$"Project references could not be resolved: {exception.Message}"]);
            }
        }
        ViewSnapshotRender render;
        try
        {
            render = await renderer.RenderAsync(source.ToRequest(Interlocked.Increment(ref _version), references), token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !token.IsCancellationRequested)
        {
            return Result(new(SnapshotStatus.Failed, exception.Message));
        }
        if (render.Png is null) return Result(new(SnapshotStatus.Failed, render.Error ?? "The view could not be rendered."));

        byte[]? approved = entry is null ? null : await store.ReadAsync(entry, token).ConfigureAwait(false);
        var options = Options;
        var outcome = await Task.Run(() => SnapshotOutcome.Evaluate(approved, render.Png, options, keepMask: false, CultureInfo.CurrentCulture), token).ConfigureAwait(false);
        if (entry is not null && approved is null && outcome.Status == SnapshotStatus.New)
            outcome = new(SnapshotStatus.Missing, $"The approved picture {entry.File} is missing. Approve the render to replace it.");
        return Result(outcome, render.Png);
    }

    /// <summary>Keeps the check's render as the approved snapshot of its view and scenario.</summary>
    public async Task<SnapshotEntry> ApproveAsync(ViewSnapshotCheck check, CancellationToken token)
    {
        if (check.Source is not { } source || check.CurrentPng is not { } png) throw new InvalidOperationException("Only a rendered view can be approved.");
        string? commit = await Task.Run(() => SnapshotGitHead.Read(source.Project.Directory), token).ConfigureAwait(false);
        return await check.Store.ApproveAsync(check.View, source.Settings, png, DateTimeOffset.UtcNow, commit, token).ConfigureAwait(false);
    }

    /// <summary>
    /// Renders every view that has approved snapshots, in every loaded project, a few at a time, and reports each
    /// result as it comes. Scenarios a view has in wpfstudio.preview.json but no snapshot for are rendered too and
    /// reported as new; snapshots whose view or scenario is gone are reported as missing without a render.
    /// <paramref name="openTexts"/> holds the editors' text by full path, taken on the UI thread before the call, since
    /// an open view is compared as it is in its editor. <paramref name="planned"/> is told how many results to expect
    /// before the first render; <paramref name="report"/> is called on a pool thread.
    /// </summary>
    public async Task CompareAllAsync(IReadOnlyList<ViewSnapshotProject> projects, IReadOnlyDictionary<string, string> openTexts, Action<int> planned,
        Action<ViewSnapshotCheck> report, CancellationToken token)
    {
        var jobs = new List<(ViewSnapshotSource Source, SnapshotStore Store, SnapshotEntry? Entry)>();
        var immediate = new List<ViewSnapshotCheck>();
        foreach (var project in projects)
        {
            token.ThrowIfCancellationRequested();
            var store = StoreFor(project);
            SnapshotIndex index;
            try
            {
                index = await store.LoadAsync(token).ConfigureAwait(false);
            }
            catch (InvalidDataException exception)
            {
                immediate.Add(new(project, SnapshotIndex.FileName, "", store, null, new(SnapshotStatus.Failed, exception.Message)));
                continue;
            }
            foreach (var group in index.Entries.GroupBy(entry => entry.View, StringComparer.OrdinalIgnoreCase))
            {
                var entries = group.ToList();
                string? path = ViewPath(project.Directory, group.Key);
                if (path is null || !File.Exists(path))
                {
                    foreach (var entry in entries)
                        immediate.Add(new(project, entry.View, entry.Settings.Scenario, store, entry, new(SnapshotStatus.Missing, "The view no longer exists. Its snapshot is kept until you delete it.")));
                    continue;
                }
                var catalog = await PreviewScenarioCatalog.LoadAsync(project.Directory, path, token).ConfigureAwait(false);
                string text;
                try
                {
                    text = openTexts.TryGetValue(path, out var open) ? open : await File.ReadAllTextAsync(path, token).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    foreach (var entry in entries)
                        immediate.Add(new(project, entry.View, entry.Settings.Scenario, store, entry, new(SnapshotStatus.Failed, "The view could not be read: " + exception.Message)));
                    continue;
                }
                foreach (var entry in entries)
                {
                    var scenario = entry.Settings.Scenario == SnapshotSettings.DefaultScenario ? null
                        : catalog.Scenarios.FirstOrDefault(candidate => candidate.Name == entry.Settings.Scenario);
                    if (entry.Settings.Scenario != SnapshotSettings.DefaultScenario && scenario is null)
                    {
                        immediate.Add(new(project, entry.View, entry.Settings.Scenario, store, entry,
                            new(SnapshotStatus.Missing, $"The scenario is no longer in {PreviewScenarioCatalog.FileName}.")));
                        continue;
                    }
                    jobs.Add((new(path, text, project, entry.Settings, scenario, host.SymbolDirectories), store, entry));
                }
                // Scenarios with nothing approved yet are rendered like the view's first snapshot, so they can be approved from the list.
                var template = entries[0].Settings;
                foreach (var scenario in new PreviewScenario?[] { null }.Concat(catalog.Scenarios))
                {
                    string name = scenario?.Name ?? SnapshotSettings.DefaultScenario;
                    if (entries.Any(entry => entry.Settings.Scenario == name)) continue;
                    jobs.Add((new(path, text, project, template with { Scenario = name }, scenario, host.SymbolDirectories), store, null));
                }
            }
        }

        planned(immediate.Count + jobs.Count);
        foreach (var check in immediate) report(check);
        int next = -1;
        async Task WorkAsync()
        {
            var renderer = renderers();
            try
            {
                for (int job = Interlocked.Increment(ref next); job < jobs.Count; job = Interlocked.Increment(ref next))
                {
                    token.ThrowIfCancellationRequested();
                    var (source, store, entry) = jobs[job];
                    ViewSnapshotCheck check;
                    try
                    {
                        check = await RenderAndCompareAsync(source, store, entry, renderer, token).ConfigureAwait(false);
                    }
                    // One view that cannot be read or compared must not end the run for the others.
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        check = new(source.Project, source.View, source.Settings.Scenario, store, entry, new(SnapshotStatus.Failed, exception.Message), source);
                    }
                    report(check);
                }
            }
            finally
            {
                await renderer.DisposeAsync().ConfigureAwait(false);
            }
        }
        int workers = Math.Clamp(MaxConcurrentRenders, 1, Math.Max(1, jobs.Count));
        if (jobs.Count > 0) await Task.WhenAll(Enumerable.Range(0, workers).Select(_ => Task.Run(WorkAsync, CancellationToken.None))).ConfigureAwait(false);
    }

    /// <summary>The full path of a view named in an index, or null when the name would leave the project folder.</summary>
    private static string? ViewPath(string projectDirectory, string view) =>
        Core.IO.RepositoryPath.TryResolveContained(projectDirectory, view, out var path) ? path : null;
}
