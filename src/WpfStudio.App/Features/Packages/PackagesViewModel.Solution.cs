using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Packages;
using WpfStudio.Workspace;

namespace WpfStudio.App.Features.Packages;

/// <summary>
/// Updates, Vulnerabilities and Consolidate for the whole solution or one project, and the reviewed edit they share: save open documents,
/// plan minimal text edits, show them in the change review, write them, restore once, and offer to undo when the restore fails.
/// </summary>
public partial class PackagesViewModel
{
    /// <summary>The ID of the scope entry that stands for the whole solution in the project dropdown.</summary>
    public const string SolutionScopeId = "*solution*";
    private readonly Func<string, IReadOnlyList<FileChange>, string, Task<bool>>? _reviewChanges;
    private readonly IDesktopService? _desktop;
    private readonly HashSet<PackageVersionRow> _observedUpdates = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<PackageVersionRow> _observedVulnerabilities = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<PackageVersionRow> _observedConsolidation = new(ReferenceEqualityComparer.Instance);
    private CancellationTokenSource _versionLoads = new();
    private string? _checkedOnOpen;
    private bool _applyingSettings;

    public ObservableCollection<PackageUpdateRow> Updates { get; } = [];
    public ObservableCollection<VulnerablePackageRow> Vulnerabilities { get; } = [];
    public ObservableCollection<PackageConsolidationRow> Consolidation { get; } = [];

    public IReadOnlyList<PackageOfferChoice> OfferChoices { get; } =
        [new("Latest version", PackageUpdateRange.Latest), new("Latest minor version", PackageUpdateRange.Minor), new("Latest patch version", PackageUpdateRange.Patch)];

    [ObservableProperty]
    public partial PackageOfferChoice SelectedOffer { get; set; } = new("Latest version", PackageUpdateRange.Latest);

    [ObservableProperty]
    public partial bool IncludeUpdatePrerelease { get; set; }

    [ObservableProperty]
    public partial bool CheckVulnerabilitiesOnOpen { get; set; }

    [ObservableProperty]
    public partial bool ShowTransitive { get; set; }

    [ObservableProperty]
    public partial bool ShowDeprecated { get; set; }

    [ObservableProperty]
    public partial string UpdatesSummary { get; set; } = "Not checked yet. Check now asks the package sources for newer versions.";

    [ObservableProperty]
    public partial string VulnerabilitiesSummary { get; set; } = "Not checked yet. Check now asks the package sources for known advisories, including transitive packages.";

    [ObservableProperty]
    public partial string ConsolidationSummary { get; set; } = "Not checked yet. Check now compares the versions each project references.";

    public bool IsSolutionScope => SelectedProject?.Id == SolutionScopeId;
    public int VulnerabilityCount => Vulnerabilities.Count;
    public bool HasVulnerabilities => Vulnerabilities.Count > 0;

    private void InitializeSolutionTools()
    {
        SelectedOffer = OfferChoices[0];
        Vulnerabilities.CollectionChanged += OnVulnerabilitiesChanged;
        Updates.CollectionChanged += OnRowsChanged;
        Vulnerabilities.CollectionChanged += OnRowsChanged;
        Consolidation.CollectionChanged += OnRowsChanged;
    }

    private void DisposeSolutionTools()
    {
        Vulnerabilities.CollectionChanged -= OnVulnerabilitiesChanged;
        Updates.CollectionChanged -= OnRowsChanged;
        Vulnerabilities.CollectionChanged -= OnRowsChanged;
        Consolidation.CollectionChanged -= OnRowsChanged;
        DetachAllRows(_observedUpdates);
        DetachAllRows(_observedVulnerabilities);
        DetachAllRows(_observedConsolidation);
    }

    private void OnVulnerabilitiesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(VulnerabilityCount));
        OnPropertyChanged(nameof(HasVulnerabilities));
    }

    private HashSet<PackageVersionRow> TrackedRowsFor(object? sender) =>
        ReferenceEquals(sender, Updates)
            ? _observedUpdates
            : ReferenceEquals(sender, Vulnerabilities)
                ? _observedVulnerabilities
                : _observedConsolidation;

    private void DetachAllRows(HashSet<PackageVersionRow> tracked)
    {
        foreach (var row in tracked)
            row.PropertyChanged -= OnRowPropertyChanged;
        tracked.Clear();
    }

    /// <summary>Row selections and target versions decide what the commands can do.</summary>
    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        var tracked = TrackedRowsFor(sender);
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            DetachAllRows(tracked);
            if (sender is IEnumerable<PackageVersionRow> current)
            {
                foreach (var row in current)
                {
                    if (tracked.Add(row))
                        row.PropertyChanged += OnRowPropertyChanged;
                }
            }
        }
        else
        {
            foreach (var row in e.OldItems?.OfType<PackageVersionRow>() ?? [])
            {
                if (tracked.Remove(row))
                    row.PropertyChanged -= OnRowPropertyChanged;
            }
            foreach (var row in e.NewItems?.OfType<PackageVersionRow>() ?? [])
            {
                if (tracked.Add(row))
                    row.PropertyChanged += OnRowPropertyChanged;
            }
        }
        NotifySolutionCommands();
    }

    private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PackageVersionRow.IsSelected) or nameof(PackageVersionRow.TargetVersion)) NotifySolutionCommands();
    }

    partial void OnIsBusyChanged(bool value) => NotifySolutionCommands();

    private void NotifySolutionCommands()
    {
        CheckUpdatesCommand.NotifyCanExecuteChanged();
        UpdateSelectedCommand.NotifyCanExecuteChanged();
        UpdateAllCommand.NotifyCanExecuteChanged();
        CheckVulnerabilitiesCommand.NotifyCanExecuteChanged();
        FixVulnerabilityCommand.NotifyCanExecuteChanged();
        CheckConsolidationCommand.NotifyCanExecuteChanged();
        ConsolidateCommand.NotifyCanExecuteChanged();
        ConvertToCentralCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Lists belong to the workspace they were checked in; a new one starts empty.</summary>
    private void ResetSolutionTools()
    {
        _versionLoads.Cancel();
        _versionLoads.Dispose();
        _versionLoads = new();
        ForgetChecksExcept(null);
    }

    /// <summary>
    /// Each list belongs to the scope (solution or project) that was checked, and its edits and recheck go to that scope. Choosing another
    /// scope empties the lists of other scopes, so Update all never edits projects outside what the dropdown shows.
    /// </summary>
    private (string Target, string Scope)? _updatesFrom, _vulnerabilitiesFrom, _consolidationFrom;

    private void ForgetChecksExcept(string? target)
    {
        bool Stale((string Target, string Scope)? from) => from is null || !string.Equals(from.Value.Target, target, StringComparison.OrdinalIgnoreCase);
        if (Stale(_updatesFrom))
        {
            _updatesFrom = null;
            Updates.Clear();
            UpdatesSummary = "Not checked yet. Check now asks the package sources for newer versions.";
        }
        if (Stale(_vulnerabilitiesFrom))
        {
            _vulnerabilitiesFrom = null;
            Vulnerabilities.Clear();
            VulnerabilitiesSummary = "Not checked yet. Check now asks the package sources for known advisories, including transitive packages.";
        }
        if (Stale(_consolidationFrom))
        {
            _consolidationFrom = null;
            Consolidation.Clear();
            ConsolidationSummary = "Not checked yet. Check now compares the versions each project references.";
        }
    }

    private static bool IsSolutionFile(string? path) => Path.GetExtension(path ?? "").ToLowerInvariant() is ".sln" or ".slnx" or ".slnf";

    private static WorkspaceProject SolutionScope(string path, int projects) =>
        new(SolutionScopeId, $"Entire solution ({projects} project{(projects == 1 ? "" : "s")})", path, null, null, false, []);

    private string ScopeName => IsSolutionScope ? "the solution" : SelectedProject?.Name ?? "the project";
    private IEnumerable<WorkspaceProject> RealProjects => Projects.Where(project => project.Id != SolutionScopeId);

    // ------------------------------------------------------------------ settings and the check after a solution opens

    partial void OnCheckVulnerabilitiesOnOpenChanged(bool value)
    {
        if (!_applyingSettings) SaveSettingsAsync(value).Forget();
    }

    private async Task SaveSettingsAsync(bool checkOnOpen)
    {
        // The other settings (the source remembered for each workspace) are kept as they are.
        try
        {
            await EnsureSettingsAsync();
            _settings = _settings with { CheckVulnerabilitiesOnOpen = checkOnOpen };
            await _service.SaveSettingsAsync(_settings);
        }
        catch (Exception ex)
        {
            Warning = "The setting could not be saved: " + ex.Message;
        }
    }

    /// <summary>
    /// After the project model of a newly opened workspace arrives (not its saved copy), checks once for vulnerable packages when the
    /// user asked for that. It waits a moment so the solution finishes appearing first, and is cancelled like any check.
    /// </summary>
    private async Task CheckOnOpenAsync(string path)
    {
        try
        {
            await EnsureSettingsAsync();
            if (!CheckVulnerabilitiesOnOpen) return;
            await Task.Delay(TimeSpan.FromSeconds(3), _time, _lifetime.Token);
            if (_disposed || IsBusy || !string.Equals(_workspacePath, path, StringComparison.OrdinalIgnoreCase)) return;
            var target = IsSolutionFile(path) ? path : RealProjects.FirstOrDefault()?.ProjectPath;
            if (target is null) return;
            await RunAsync("Checking the solution for vulnerable packages…", token => CheckVulnerabilitiesCoreAsync(target, IsSolutionFile(path) ? "the solution" : Path.GetFileNameWithoutExtension(target), token));
            if (Vulnerabilities.Count > 0 && !_disposed)
            {
                _messenger.Send(new PackageStatusReportedMessage(
                    this,
                    $"{Vulnerabilities.Count} vulnerable package{(Vulnerabilities.Count == 1 ? "" : "s")} found. Open Tools > NuGet packages > Vulnerabilities to fix them."));
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested || _disposed)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Vulnerability check on open failed");
            Warning = "The vulnerability check could not run: " + ex.Message;
        }
    }

    private void ScheduleCheckOnOpen(WorkspaceSnapshot? workspace)
    {
        // Closing the solution forgets it, so opening it again checks again.
        if (workspace is null)
        {
            _checkedOnOpen = null;
            return;
        }
        if (workspace.Cached || string.Equals(_checkedOnOpen, workspace.Path, StringComparison.OrdinalIgnoreCase)) return;
        _checkedOnOpen = workspace.Path;
        CheckOnOpenAsync(workspace.Path).Forget();
    }

    // ------------------------------------------------------------------ checks

    private bool CanCheck() => !_disposed && !IsBusy && SelectedProject is not null;

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckUpdatesAsync() => await RunAsync("Asking the package sources for newer versions…", token => CheckUpdatesCoreAsync(SelectedProject!.ProjectPath, ScopeName, token));

    private async Task CheckUpdatesCoreAsync(string target, string scope, CancellationToken token)
    {
        await EnsureSourcesAsync(target, token);
        var report = await _service.ListAsync(new(target, PackageListKind.Outdated, IncludePrerelease: IncludeUpdatePrerelease, Range: SelectedOffer.Range), token);
        token.ThrowIfCancellationRequested();
        var rows = PackageSummaries.Updates(report);
        Updates.Clear();
        foreach (var row in rows)
        {
            Updates.Add(new(row, LoadRowVersionsAsync));
        }
        _updatesFrom = (target, scope);
        UpdatesSummary = rows.Count == 0 ? $"Every package in {scope} is up to date ({SelectedOffer.Label.ToLowerInvariant()})."
            : $"{rows.Count} package{(rows.Count == 1 ? " has" : "s have")} newer versions in {scope}{Truncated(rows)}. Choose the versions, then update.";
        Status = UpdatesSummary;
        await ShowProblemsAsync(report, target, token);
    }

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckVulnerabilitiesAsync() => await RunAsync("Asking the package sources for known vulnerabilities…", token => CheckVulnerabilitiesCoreAsync(SelectedProject!.ProjectPath, ScopeName, token));

    private async Task CheckVulnerabilitiesCoreAsync(string target, string scope, CancellationToken token)
    {
        await EnsureSourcesAsync(target, token);
        var report = await _service.ListAsync(new(target, PackageListKind.Vulnerable, IncludeTransitive: true), token);
        token.ThrowIfCancellationRequested();
        var summaries = PackageSummaries.Vulnerabilities(report);
        Vulnerabilities.Clear();
        foreach (var summary in summaries)
        {
            Vulnerabilities.Add(new(summary, LoadRowVersionsAsync));
        }
        _vulnerabilitiesFrom = (target, scope);
        VulnerabilitiesSummary = summaries.Count == 0 ? $"No known vulnerabilities in {scope} with the configured sources."
            : $"{summaries.Count} vulnerable package{(summaries.Count == 1 ? "" : "s")} in {scope}{Truncated(summaries)}. Open an advisory to see the fixed versions.";
        Status = VulnerabilitiesSummary;
        await ShowProblemsAsync(report, target, token);
        // What brings each transitive package in, from the restore graphs: no command, no source.
        var transitive = Vulnerabilities.Where(row => row.IsTransitive).ToArray();
        if (transitive.Length > 0)
        {
            var assets = transitive.SelectMany(row => row.Summary.Usages).Select(usage => usage.ProjectPath).Distinct(StringComparer.OrdinalIgnoreCase)
                .ToDictionary(path => path, AssetsPath, StringComparer.OrdinalIgnoreCase);
            var parents = await Task.Run(() =>
            {
                var graphs = assets.ToDictionary(pair => pair.Key, pair => ReadGraph(pair.Value), StringComparer.OrdinalIgnoreCase);
                return transitive.Select(row => string.Join("; ", row.Summary.Usages.Select(usage =>
                    graphs[usage.ProjectPath] is { } graph && graph.BroughtInBy(row.Id) is { Count: > 0 } by ? $"{string.Join(", ", by)} in {usage.ProjectName}" : null).Where(text => text is not null))).ToArray();
            }, token);
            for (var i = 0; i < transitive.Length; i++) transitive[i].BroughtInBy = parents[i].Length == 0 ? "Transitive; restore the project to see what brings it in" : "Brought in by " + parents[i];
        }
        // The newest versions of the first few rows, so Fix has a version to offer without opening each dropdown.
        foreach (var row in Vulnerabilities.Take(10)) LoadRowVersionsAsync(row).Forget();
    }

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckConsolidationAsync() => await RunAsync("Comparing package versions across projects…", token => CheckConsolidationCoreAsync(SelectedProject!.ProjectPath, ScopeName, token));

    private async Task CheckConsolidationCoreAsync(string target, string scope, CancellationToken token)
    {
        var report = await _service.ListAsync(new(target, PackageListKind.Installed), token);
        token.ThrowIfCancellationRequested();
        var rows = PackageSummaries.Consolidation(report);
        Consolidation.Clear();
        foreach (var row in rows)
        {
            Consolidation.Add(new(row, LoadRowVersionsAsync));
        }
        _consolidationFrom = (target, scope);
        ConsolidationSummary = rows.Count == 0 ? $"Each package is at one version across {scope}."
            : $"{rows.Count} package{(rows.Count == 1 ? " is" : "s are")} referenced at more than one version in {scope}{Truncated(rows)}.";
        Status = ConsolidationSummary;
        await ShowProblemsAsync(report, target, token);
        await EnsureSourcesAsync(target, token);
    }

    private static string Truncated<T>(IReadOnlyList<T> rows) => PackageSummaries.IsTruncated(rows) ? $" (the first {PackageSummaries.MaxRows} are shown; choose one project to see the rest)" : "";

    /// <summary>The SDK's problems, and the projects it cannot read because they use packages.config, as the warning line.</summary>
    private async Task ShowProblemsAsync(PackageListReport report, string target, CancellationToken token)
    {
        var notes = new List<string>();
        if (report.ProblemText is { Length: > 0 } problems) notes.Add(problems);
        if (IsSolutionFile(target))
        {
            var paths = RealProjects.Select(project => project.ProjectPath).ToArray();
            var legacy = await Task.Run(() => paths.Where(path => ProjectDiscovery.FindPackagesConfig(path) is not null).Select(Path.GetFileNameWithoutExtension).ToArray(), token);
            if (legacy.Length > 0) notes.Add($"Not checked: {string.Join(", ", legacy)} {(legacy.Length == 1 ? "lists its" : "list their")} packages in packages.config, which this needs as PackageReference.");
        }
        Warning = string.Join(" ", notes);
    }

    /// <summary>The sources the target's NuGet.Config enables, for the version dropdowns; read once per workspace.</summary>
    private async Task EnsureSourcesAsync(string target, CancellationToken token)
    {
        if (Sources.Count > 0) return;
        var sources = await _service.ReadSourcesAsync(Path.GetDirectoryName(Path.GetFullPath(target))!, token);
        token.ThrowIfCancellationRequested();
        if (Sources.Count > 0) return;
        FillSources(sources, SelectedSource?.Address);
    }

    /// <summary>Fills a row's dropdown from the selected source. Never busy: the rest of the pane stays usable while it loads.</summary>
    private async Task LoadRowVersionsAsync(PackageVersionRow row)
    {
        var source = SelectedSource ?? Sources.FirstOrDefault();
        if (source is null)
        {
            row.AllowReload();
            return;
        }
        var token = _versionLoads.Token;
        try
        {
            var prerelease = IncludeUpdatePrerelease || row.Versions.Any(PackageVersions.IsPrerelease);
            var versions = await LoadFeedVersionsAsync(source, row.Id, prerelease, token);
            if (token.IsCancellationRequested || _disposed) return;
            row.SetVersions(versions);
        }
        catch (OperationCanceledException)
        {
            row.AllowReload();
        }
        catch (Exception ex)
        {
            row.AllowReload();
            if (!token.IsCancellationRequested)
            {
                Warning = $"The versions of {row.Id} could not be loaded from {source.Name}: {ex.Message}";
            }
        }
    }

    private string AssetsPath(string projectPath) =>
        RealProjects.FirstOrDefault(project => project.ProjectPath.Equals(projectPath, StringComparison.OrdinalIgnoreCase))?.ProjectAssetsPath
        ?? Path.Combine(Path.GetDirectoryName(projectPath)!, "obj", "project.assets.json");

    private static PackageAssetsGraph? ReadGraph(string assetsPath)
    {
        try
        {
            return File.Exists(assetsPath) ? PackageAssetsGraph.Parse(File.ReadAllText(assetsPath)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ reviewed edits

    private bool CanUpdateSelected() => CanCheck() && Updates.Any(row => row.IsSelected && PackageVersions.IsExact(row.TargetVersion));
    private bool CanUpdateAll() => CanCheck() && Updates.Count > 0;

    [RelayCommand(CanExecute = nameof(CanUpdateSelected))]
    private Task UpdateSelectedAsync() => UpdateAsync(Updates.Where(row => row.IsSelected).ToArray());

    [RelayCommand(CanExecute = nameof(CanUpdateAll))]
    private Task UpdateAllAsync() => UpdateAsync(Updates.ToArray());

    private Task UpdateAsync(IReadOnlyList<PackageUpdateRow> rows)
    {
        var changes = rows.Where(row => PackageVersions.IsExact(row.TargetVersion))
            .SelectMany(row => row.Summary.Usages.Select(usage => new PackageVersionChange(usage.ProjectPath, row.Id, row.TargetVersion))).ToArray();
        var (target, scope) = _updatesFrom ?? (SelectedProject!.ProjectPath, ScopeName);
        return ApplyEditsAsync($"Update {rows.Count} package{(rows.Count == 1 ? "" : "s")}", planner => planner.SetVersions(changes),
            $"Updated {rows.Count} package{(rows.Count == 1 ? "" : "s")}.", token => CheckUpdatesCoreAsync(target, scope, token));
    }

    private bool CanFix(VulnerablePackageRow? row) => CanCheck() && row is not null && PackageVersions.IsExact(row.TargetVersion) && PackageVersions.Compare(row.TargetVersion, row.Version) > 0;

    /// <summary>Top-level uses get the new version; projects that only get the package through another one reference it directly at that version.</summary>
    [RelayCommand(CanExecute = nameof(CanFix))]
    private Task FixVulnerabilityAsync(VulnerablePackageRow? row)
    {
        if (row is null) return Task.CompletedTask;
        var version = row.TargetVersion;
        var update = row.Summary.Usages.Where(usage => !usage.IsTransitive).Select(usage => new PackageVersionChange(usage.ProjectPath, row.Id, version)).ToArray();
        var add = row.Summary.Usages.Where(usage => usage.IsTransitive).Select(usage => new PackageVersionChange(usage.ProjectPath, row.Id, version)).ToArray();
        var (target, scope) = _vulnerabilitiesFrom ?? (SelectedProject!.ProjectPath, ScopeName);
        return ApplyEditsAsync(
            $"Fix {row.Id} {row.Version}",
            planner =>
            {
                planner.SetVersions(update);
                return planner.AddDirectReferences(add);
            },
            $"{row.Id} is now at {version}.",
            token => CheckVulnerabilitiesCoreAsync(target, scope, token));
    }

    [RelayCommand]
    private void OpenAdvisory(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || _desktop is null) return;
        try
        {
            _desktop.OpenUrl(url);
        }
        catch (Exception ex)
        {
            Warning = "The advisory could not be opened: " + ex.Message;
        }
    }

    private bool CanConsolidate(PackageConsolidationRow? row) => CanCheck() && row is not null && PackageVersions.IsExact(row.TargetVersion);

    [RelayCommand(CanExecute = nameof(CanConsolidate))]
    private Task ConsolidateAsync(PackageConsolidationRow? row)
    {
        if (row is null) return Task.CompletedTask;
        var version = row.TargetVersion;
        var changes = row.Summary.Usages.Where(usage => !PackageVersions.AreEqual(usage.ResolvedVersion, version))
            .Select(usage => new PackageVersionChange(usage.ProjectPath, row.Id, version)).ToArray();
        var (target, scope) = _consolidationFrom ?? (SelectedProject!.ProjectPath, ScopeName);
        return ApplyEditsAsync($"Consolidate {row.Id} at {version}", planner => planner.SetVersions(changes),
            $"{row.Id} is at {version} in every project.", token => CheckConsolidationCoreAsync(target, scope, token));
    }

    private bool CanConvert() => CanCheck() && IsSolutionScope;

    /// <summary>Moves every version into a new Directory.Packages.props beside the solution, as one reviewed change.</summary>
    [RelayCommand(CanExecute = nameof(CanConvert))]
    private async Task ConvertToCentralAsync()
    {
        var solution = SelectedProject!.ProjectPath;
        var projects = RealProjects.Select(project => project.ProjectPath).ToArray();
        var props = Path.Combine(Path.GetDirectoryName(solution)!, CentralPackageManagement.PropsFileName);
        await ApplyEditsAsync("Convert to central package management", planner =>
        {
            var modern = projects.Where(path => ProjectDiscovery.FindPackagesConfig(path) is null).ToArray();
            return planner.ConvertToCentral(modern, props);
        }, "The solution now uses central package management.", token => CheckConsolidationCoreAsync(solution, "the solution", token));
    }

    /// <summary>
    /// The one path every solution edit takes. A failed restore offers to put the files back; a cancelled one keeps the edits, which the
    /// next restore or build finishes. The language workspace reloads whatever happened after files were written.
    /// </summary>
    private async Task ApplyEditsAsync(string title, Func<PackageEditPlanner, PackageEditPlan> build, string done, Func<CancellationToken, Task> recheck)
    {
        var workspace = _workspacePath;
        var fallbackTarget = SelectedProject?.ProjectPath;
        await RunAsync(title + "…", async token =>
        {
            if (_reviewChanges is null) throw new InvalidOperationException("Package edits need the change review, which is not available here.");
            if (!await _saveBeforeChange())
            {
                Status = "Package change cancelled because modified documents could not be saved.";
                return;
            }
            token.ThrowIfCancellationRequested();
            var plan = await Task.Run(() => build(new PackageEditPlanner(PackageEditFiles.ReadText)), token);
            token.ThrowIfCancellationRequested();
            Warning = string.Join(" ", plan.Skipped);
            if (plan.IsEmpty)
            {
                Status = plan.Skipped.Count == 0 ? "Nothing to change: every version is already as chosen." : "Nothing was changed. " + plan.Skipped[0];
                return;
            }
            var changes = plan.Files.Select(file => new FileChange(file.Path, file.Before, file.After, file.Summary)).ToArray();
            var notes = plan.Skipped.Count == 0 ? "Restore runs once after the files are written." : "Left alone:" + Environment.NewLine + string.Join(Environment.NewLine, plan.Skipped);
            if (!await _reviewChanges(title, changes, notes))
            {
                Status = "Package change cancelled. Nothing was written.";
                return;
            }
            token.ThrowIfCancellationRequested();
            var written = await PackageEditFiles.WriteAsync(plan, token);
            SetOutput("");
            var output = NewOutput();
            try
            {
                foreach (var file in written) AppendOutput($"Changed {file.Path}");
                var result = await _service.RestoreAsync(RestoreTarget(workspace, fallbackTarget, plan), output, token);
                // The output streams in as it comes; a failure whose last words are not there yet (a restore stopped by its time limit) is added.
                if (result.ExitCode != 0 && result.Display.Trim() is { Length: > 0 } failure && !Output.Contains(failure.Split('\n')[^1].Trim(), StringComparison.Ordinal)) AppendOutput(failure);
                if (result.ExitCode == 0) Status = done + " Restore completed.";
                else
                {
                    Status = $"Restore failed (exit code {result.ExitCode}). The package output below says why.";
                    if (await _dialogs.ConfirmAsync("Restore failed", $"Restore failed after changing {written.Count} file{(written.Count == 1 ? "" : "s")}. Put the files back as they were?"))
                    {
                        var kept = await PackageEditFiles.UndoAsync(written);
                        Status = kept.Count == 0 ? "The package edits were undone. Fix the cause in the package output, then try again."
                            : $"The package edits were undone except in {string.Join(", ", kept.Select(Path.GetFileName))}, which changed again since.";
                        return;
                    }
                }
            }
            finally
            {
                if (!_disposed)
                {
                    try
                    {
                        await _workspaceChanged();
                    }
                    catch (Exception ex)
                    {
                        AppendOutput("Workspace refresh failed: " + ex.Message);
                        Warning = "Package files changed. Reopen the workspace if language services are stale.";
                    }
                }
            }
            var status = Status;
            await recheck(token);
            Status = status;
        });
    }

    /// <summary>One project when only it changed, else the solution, so every project a shared props file affects is restored.</summary>
    private static string RestoreTarget(string? workspace, string? fallback, PackageEditPlan plan)
    {
        var projects = plan.Files.Where(file => file.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (projects.Length == 1 && plan.Files.Count == 1) return projects[0].Path;
        return IsSolutionFile(workspace) ? workspace! : fallback ?? projects.FirstOrDefault()?.Path ?? workspace!;
    }

    private Progress<string> NewOutput()
    {
        var epoch = ++_outputEpoch;
        return new(line =>
        {
            if (!_disposed && _outputEpoch == epoch) AppendOutput(line);
        });
    }

    // ------------------------------------------------------------------ Installed: transitive packages and deprecation marks

    partial void OnShowTransitiveChanged(bool value) => ReloadInstalled(value, row => row.IsTransitive ? null : row);
    partial void OnShowDeprecatedChanged(bool value) => ReloadInstalled(value, row => row with { Deprecation = null });

    /// <summary>Turning an option on reads the project again; turning it off only takes the extra rows or marks away.</summary>
    private void ReloadInstalled(bool on, Func<InstalledPackage, InstalledPackage?> strip)
    {
        if (on)
        {
            if (_active && CanRefresh())
            {
                RefreshCommand.Execute(null);
            }
            return;
        }
        var rows = Installed.Select(strip).OfType<InstalledPackage>().ToArray();
        Installed.Clear();
        foreach (var row in rows)
        {
            Installed.Add(row);
        }
    }

    private async Task AddInstalledExtrasAsync(WorkspaceProject project, CancellationToken token)
    {
        if (ShowTransitive)
        {
            var assets = AssetsPath(project.ProjectPath);
            var graph = await Task.Run(() => ReadGraph(assets), token);
            token.ThrowIfCancellationRequested();
            if (graph is null) Warning = "Restore the project to see its transitive packages: restore writes the dependency graph they come from.";
            else foreach (var package in graph.TransitivePackages().Take(2000))
                    Installed.Add(new(package.Id, "", package.Version, string.Join(", ", package.Frameworks), string.Join(", ", package.BroughtInBy)));
        }
        if (ShowDeprecated && ProjectDiscovery.FindPackagesConfig(project.ProjectPath) is null)
        {
            try
            {
                var deprecations = PackageSummaries.Deprecations(await _service.ListAsync(new(project.ProjectPath, PackageListKind.Deprecated), token));
                token.ThrowIfCancellationRequested();
                for (var i = 0; i < Installed.Count; i++)
                    if (!Installed[i].IsTransitive && deprecations.TryGetValue(Installed[i].Id, out var deprecation)) Installed[i] = Installed[i] with { Deprecation = deprecation.Text };
            }
            catch (PackageListException ex)
            {
                Warning = "Deprecated packages could not be checked: " + ex.Message;
            }
        }
    }
}
