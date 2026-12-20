using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Resources;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Resx;
using WpfStudio.Core.Text;
using WpfStudio.Core.Wpf.XamlLocalise;

namespace WpfStudio.App.Features.XamlLocalise;

/// <summary>Where to look for XAML text: the active file, or every XAML file of one loaded project.</summary>
public sealed record XamlLocaliseScope(string Display, IReadOnlyList<string> Files, string? ProjectDirectory)
{
    /// <summary>A file of the scope, from which Move to resource's search for targets finds the project.</summary>
    public string ProbePath => Files[0];
}

/// <summary>
/// "Find XAML text to move to resources": scans a file or a project for text a person reads, lists it in a table with a
/// suggested resource name per text, and moves the ticked texts to one .resx in a single reviewed change. The scan runs off
/// the UI thread and can be cancelled; its results stay until a file in the scope changes.
/// </summary>
public sealed partial class XamlLocaliseViewModel(IResxEditingHost host, ResxEditingCoordinator resx) : ObservableObject
{
    private CancellationTokenSource? _scan;
    private IReadOnlyList<XamlLocaliseFileScan> _scans = [];
    // The scope the list is from, which a cancelled scan of another scope does not change.
    private XamlLocaliseScope? _scannedScope;
    private string _sourceAssembly = "";
    private bool _bulk;
    private bool _choosingScope;

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    /// <summary>Raised when the overlay opens or closes, so the designer's native preview can step aside.</summary>
    public event Action? OpenChanged;
    partial void OnIsOpenChanged(bool value) => OpenChanged?.Invoke();

    [ObservableProperty]
    public partial IReadOnlyList<XamlLocaliseScope> Scopes { get; private set; } = [];

    [ObservableProperty]
    public partial XamlLocaliseScope? Scope { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelScanCommand), nameof(ApplyCommand))]
    public partial bool IsScanning { get; private set; }

    /// <summary>"Reading file 12 of 40…" while scanning; what happened otherwise.</summary>
    [ObservableProperty]
    public partial string Progress { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<ResxMoveTarget> Targets { get; private set; } = [];

    [ObservableProperty]
    public partial ResxMoveTarget? Target { get; set; }

    /// <summary>What to do when no .resx can take the texts; empty otherwise.</summary>
    [ObservableProperty]
    public partial string TargetMessage { get; private set; } = "";

    public System.Collections.ObjectModel.ObservableCollection<XamlLocaliseRowViewModel> Rows { get; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<XamlLocaliseRowViewModel> VisibleRows { get; private set; } = [];

    [ObservableProperty]
    public partial XamlLocaliseRowViewModel? SelectedRow { get; set; }

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    /// <summary>Texts that are the same character for character get one resource name.</summary>
    [ObservableProperty]
    public partial bool ShareIdenticalKeys { get; set; } = true;

    /// <summary>"42 texts in 9 files · 37 ticked · 5 use existing keys · 3 need a hand".</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    /// <summary>The files that were not read, one per line with the parser's message.</summary>
    [ObservableProperty]
    public partial string Skipped { get; private set; } = "";

    /// <summary>A file in the scope changed since the scan, so the list no longer says what is in the files.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    public partial bool IsOutOfDate { get; private set; }

    [ObservableProperty]
    public partial bool HasResults { get; private set; }

    /// <summary>Why the texts cannot be moved yet; empty when they can.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    public partial string ApplyError { get; private set; } = "";

    private IReadOnlyList<ResxEntry> Existing => Target?.Neutral.Entries ?? [];

    partial void OnScopeChanged(XamlLocaliseScope? value)
    {
        if (!_choosingScope && value is not null) host.GuardAsync(ScanAsync).Forget(host.ReportFault);
    }

    partial void OnTargetChanged(ResxMoveTarget? value) => Suggest();
    partial void OnShareIdenticalKeysChanged(bool value) => Suggest();
    partial void OnFilterChanged(string value) => UpdateVisible();
    partial void OnIsScanningChanged(bool value) => Check();
    partial void OnIsOutOfDateChanged(bool value) => Check();

    /// <summary>
    /// Opens the overlay. The scopes are the active XAML file and the loaded projects with XAML, the active file's project
    /// first. A list from before is kept, and checked against the files, when its scope is still offered; otherwise the first
    /// scope is scanned.
    /// </summary>
    public async Task ShowAsync()
    {
        var scopes = ListScopes();
        if (scopes.Count == 0)
        {
            host.ReportStatus("Open a XAML file, or a solution with XAML files, to find text to move to resources.");
            return;
        }
        var previous = _scannedScope;
        Scopes = scopes;
        var kept = HasResults && previous is not null ? scopes.FirstOrDefault(scope => SameScope(scope, previous)) : null;
        // Choosing a scope in the list scans it; here the scan, if any, follows below.
        _choosingScope = true;
        try
        {
            Scope = kept ?? scopes[0];
        }
        finally
        {
            _choosingScope = false;
        }
        IsOpen = true;
        if (kept is null) await ScanAsync();
        else
        {
            if (await RefreshTargetsAsync()) Progress = $"{Target?.Name} changed since the scan; the names were checked against it again.";
            await CheckUpToDateAsync();
        }
    }

    private static bool SameScope(XamlLocaliseScope a, XamlLocaliseScope b) =>
        a.Display == b.Display && a.Files.SequenceEqual(b.Files, StringComparer.OrdinalIgnoreCase);

    private List<XamlLocaliseScope> ListScopes()
    {
        var scopes = new List<XamlLocaliseScope>();
        var active = host.ActiveEditor is { IsXaml: true } editor ? editor.State.Path : null;
        var projects = host.LoadedProjects;
        var owner = active is null ? null : projects.FirstOrDefault(project => project.Files.Any(file => file.Path.Equals(active, StringComparison.OrdinalIgnoreCase)));
        if (active is not null) scopes.Add(new($"This file ({Path.GetFileName(active)})", [active], owner is null ? null : Path.GetDirectoryName(owner.ProjectPath)));
        foreach (var project in projects.OrderBy(project => !ReferenceEquals(project, owner)).ThenBy(project => project.Name, StringComparer.OrdinalIgnoreCase))
        {
            var directory = Path.GetDirectoryName(project.ProjectPath) ?? "";
            var files = project.Files
                .Where(file => !file.IsGenerated && file.Path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) && !XamlLocaliseScanner.IsBuildOutput(directory, file.Path))
                .Select(file => file.Path).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
            if (files.Length == 0) continue;
            scopes.Add(new($"{project.Name} · {files.Length} XAML file{(files.Length == 1 ? "" : "s")}", files, directory));
        }
        return scopes;
    }

    // ------------------------------------------------------------------ Scan
    [RelayCommand]
    private Task RescanAsync() => host.GuardAsync(ScanAsync);

    /// <summary>Reads every file of the scope off the UI thread (open documents as they are in the editor) and lists their texts.</summary>
    private async Task ScanAsync()
    {
        if (Scope is not { } scope) return;
        _scan?.Cancel();
        using var scan = CancellationTokenSource.CreateLinkedTokenSource(host.Lifetime);
        _scan = scan;
        var token = scan.Token;
        IsScanning = true;
        IsOutOfDate = false;
        Progress = "Looking for .resx files with a strongly typed class…";
        try
        {
            var (targets, assembly) = await resx.FindTargetsAsync(scope.ProbePath, xaml: true, token);
            var open = OpenTexts(scope.Files);
            int total = scope.Files.Count;
            var scans = await Task.Run(async () =>
            {
                var results = new List<XamlLocaliseFileScan>(total);
                for (int i = 0; i < total; i++)
                {
                    token.ThrowIfCancellationRequested();
                    int number = i + 1;
                    host.UiDispatcher.Post(() =>
                    {
                        if (ReferenceEquals(_scan, scan)) Progress = $"Reading file {number} of {total}…";
                    });
                    var path = scope.Files[i];
                    var text = open.TryGetValue(path, out var content) ? content : await ReadDiskAsync(path, token);
                    results.Add(text is null ? new(path, "", [], "The file could not be read.") : XamlLocaliseScanner.Scan(path, text));
                }
                return results;
            }, token);
            if (!ReferenceEquals(_scan, scan)) return;
            _scans = scans;
            _scannedScope = scope;
            _sourceAssembly = assembly;
            ShowResults(scope, targets);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (ReferenceEquals(_scan, scan)) Progress = HasResults ? $"Scan cancelled; the list is still that of {_scannedScope?.Display}." : "Scan cancelled.";
        }
        finally
        {
            if (ReferenceEquals(_scan, scan))
            {
                _scan = null;
                IsScanning = false;
            }
        }
    }

    [RelayCommand(CanExecute = nameof(IsScanning))]
    private void CancelScan() => _scan?.Cancel();

    private Dictionary<string, string> OpenTexts(IEnumerable<string> paths)
    {
        var open = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths) if (host.DocumentStore.Find(path) is { } document) open[path] = document.Content;
        return open;
    }

    private static async Task<string?> ReadDiskAsync(string path, CancellationToken token)
    {
        try
        {
            return File.Exists(path) ? TextEncoding.Decode(await File.ReadAllBytesAsync(path, token)).Text : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void ShowResults(XamlLocaliseScope scope, IReadOnlyList<ResxMoveTarget> targets)
    {
        _bulk = true;
        try
        {
            Rows.Clear();
            foreach (var file in _scans)
                foreach (var finding in file.Findings)
                {
                    var row = new XamlLocaliseRowViewModel(finding, Location(scope, finding), RowChanged);
                    row.SetTicked(finding.IsSuggested);
                    Rows.Add(row);
                }
            SetTargets(targets, null);
            Skipped = string.Join(Environment.NewLine, _scans.Where(file => file.Skipped is not null).Select(file => $"{Path.GetFileName(file.Path)}: {file.Skipped}"));
            HasResults = true;
        }
        finally
        {
            _bulk = false;
        }
        Suggest();
        UpdateVisible();
        Progress = Rows.Count == 0 ? "No text to move was found." : "";
    }

    /// <summary>The targets, the .resx with the most entries first (most likely the app's main one) and one XAML cannot use last; the choice by path.</summary>
    private void SetTargets(IReadOnlyList<ResxMoveTarget> targets, string? chosen)
    {
        Targets = targets.OrderBy(target => !target.IsAvailable).ThenByDescending(target => target.Neutral.Entries.Count).ToArray();
        TargetMessage = Targets.Count == 0
            ? "No .resx with a strongly typed class is in this project or the projects it references. Open a .resx, tick Public and choose Create strongly typed class in its table, then scan again."
            : Targets.All(target => !target.IsAvailable) ? Targets[0].Unavailable! : "";
        Target = (chosen is null ? null : Targets.FirstOrDefault(target => target.ResxPath.Equals(chosen, StringComparison.OrdinalIgnoreCase)))
            ?? Targets.FirstOrDefault(target => target.IsAvailable) ?? Targets.FirstOrDefault();
    }

    /// <summary>
    /// Reads the targets again, so names are reused and checked against the .resx as it is now rather than as it was at the
    /// scan: an entry edited or deleted since must not be referenced as if it still held the text. True when the chosen
    /// target's text changed (or it is gone); the names are then suggested and checked again.
    /// </summary>
    private async Task<bool> RefreshTargetsAsync()
    {
        if (_scannedScope is not { } scope) return false;
        var previous = Target;
        var (targets, _) = await resx.FindTargetsAsync(scope.ProbePath, xaml: true, host.Lifetime);
        _bulk = true;
        try
        {
            SetTargets(targets, previous?.ResxPath);
        }
        finally
        {
            _bulk = false;
        }
        Suggest();
        return previous is not null && (Target is null || !Target.ResxPath.Equals(previous.ResxPath, StringComparison.OrdinalIgnoreCase) || Target.Neutral.Text != previous.Neutral.Text);
    }

    private static string Location(XamlLocaliseScope scope, XamlLocaliseFinding finding)
    {
        var path = scope.ProjectDirectory is { } directory ? Path.GetRelativePath(directory, finding.Path).Replace('\\', '/') : Path.GetFileName(finding.Path);
        return $"{path}:{finding.Line}";
    }

    // ------------------------------------------------------------------ Names and checks
    /// <summary>Suggests a name for every row whose name was not typed, then checks them all.</summary>
    private void Suggest()
    {
        if (_bulk) return;
        var rows = Rows.ToArray();
        var keys = XamlLocaliseKeys.Suggest(rows.Select(row => row.Finding).ToArray(), Existing, ShareIdenticalKeys);
        // A typed name stays, and nothing else is given it.
        var typed = rows.Where(row => row.KeyEdited).Select(row => row.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var taken = new HashSet<string>(Existing.Select(entry => entry.Name), StringComparer.OrdinalIgnoreCase);
        taken.UnionWith(typed);
        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i].KeyEdited || keys[i] is not { } key) continue;
            var name = key.UsesExisting || !typed.Contains(key.Key) ? key.Key : XamlLocaliseKeys.Candidate(rows[i].Finding, taken);
            rows[i].Suggest(name);
        }
        Check();
    }

    private void RowChanged(XamlLocaliseRowViewModel row, string property)
    {
        if (_bulk) return;
        // With one name for identical text, a typed name is the name of every row with that text.
        if (property == nameof(XamlLocaliseRowViewModel.Key) && ShareIdenticalKeys)
            foreach (var other in Rows)
                if (!ReferenceEquals(other, row) && other.CanMove && other.Finding.Text == row.Finding.Text)
                {
                    other.Suggest(row.Key);
                    other.KeyEdited = true;
                }
        Check();
    }

    /// <summary>Checks every ticked name against the target and the other ticked rows, and updates the summary and what Apply needs.</summary>
    private void Check()
    {
        if (_bulk) return;
        var existing = Existing;
        var ticked = Rows.Where(row => row.IsTicked && row.CanMove).ToArray();
        var byKey = ticked.GroupBy(row => row.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.OrdinalIgnoreCase);
        int errors = 0;
        foreach (var row in Rows)
        {
            if (!row.IsTicked || !row.CanMove)
            {
                row.SetCheck("", false);
                continue;
            }
            var others = byKey[row.Key].Where(other => !ReferenceEquals(other, row)).Select(other => (other.Key, other.Finding.Text));
            var error = XamlLocaliseKeys.Validate(row.Key, row.Finding.Text, existing, others, out var usesExisting) ?? "";
            row.SetCheck(error, usesExisting);
            if (error.Length != 0) errors++;
        }
        int files = Rows.Select(row => row.Finding.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        int skipped = _scans.Count(file => file.Skipped is not null);
        int reused = ticked.Count(row => row.UsesExisting);
        int blocked = Rows.Count(row => !row.CanMove);
        Summary = !HasResults ? "" : string.Join(" · ", new[]
        {
            $"{Rows.Count} text{Plural(Rows.Count)} in {files} file{Plural(files)}",
            $"{ticked.Length} ticked",
            reused == 1 ? "1 uses an existing key" : $"{reused} use existing keys",
            blocked == 1 ? "1 needs a hand" : $"{blocked} need a hand",
            skipped == 0 ? "" : $"{skipped} file{Plural(skipped)} skipped",
        }.Where(part => part.Length != 0));
        ApplyError = IsScanning ? "" : !HasResults ? "Scan first."
            : IsOutOfDate ? "A file changed since the scan. Scan again."
            : Target is null ? "Choose the .resx the texts go to."
            : Target.Unavailable is { } reason ? reason
            : ticked.Length == 0 ? "Tick the texts to move."
            : errors != 0 ? $"{errors} name{Plural(errors)} need{(errors == 1 ? "s" : "")} fixing."
            : "";
    }

    private static string Plural(int count) => count == 1 ? "" : "s";

    private void UpdateVisible()
    {
        var filter = Filter.Trim();
        VisibleRows = filter.Length == 0 ? Rows.ToArray() : Rows.Where(row => row.Matches(filter)).ToArray();
    }

    // ------------------------------------------------------------------ Ticks
    [RelayCommand]
    private void TickAll() => Tick(_ => true);

    [RelayCommand]
    private void TickNone() => Tick(_ => false);

    [RelayCommand]
    private void TickSuggested() => Tick(row => row.Finding.IsSuggested);

    /// <summary>Ticks the rows the filter shows; the others keep their ticks.</summary>
    private void Tick(Func<XamlLocaliseRowViewModel, bool> tick)
    {
        foreach (var row in VisibleRows) row.SetTicked(tick(row));
        Check();
    }

    // ------------------------------------------------------------------ Up to date
    /// <summary>Compares every scanned file with its text now: the open document's, or the disk's.</summary>
    private async Task CheckUpToDateAsync()
    {
        if (!HasResults || IsScanning) return;
        var scans = _scans;
        var open = OpenTexts(scans.Select(file => file.Path));
        var token = host.Lifetime;
        bool changed = await Task.Run(async () =>
        {
            foreach (var file in scans)
            {
                var now = open.TryGetValue(file.Path, out var text) ? text : await ReadDiskAsync(file.Path, token);
                if ((now ?? "") != file.Text) return true;
            }
            return false;
        }, token);
        if (ReferenceEquals(scans, _scans) && changed)
        {
            IsOutOfDate = true;
            Progress = "A file in the scope changed since the scan, so this list is out of date.";
        }
    }

    // ------------------------------------------------------------------ Apply and go to
    private bool CanApply() => ApplyError.Length == 0 && !IsScanning;

    /// <summary>
    /// Moves the ticked texts: one reviewed change adds the new entries to the .resx, updates its generated class and rewrites
    /// each XAML file. Every file is planned against the text it was scanned from, which is checked again first; a file that
    /// changed since is not overwritten, and the list says it is out of date.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    private Task ApplyAsync() => host.GuardAsync(ApplyCoreAsync);

    private async Task ApplyCoreAsync()
    {
        Check();
        if (!CanApply()) return;
        // The .resx may have changed since the scan or the last opening: names that reuse an entry are only right if it still
        // holds the text, so they are checked again first, and nothing is moved when that changes the picture.
        if (await RefreshTargetsAsync())
        {
            Progress = $"{Target?.Name} changed since the scan; the names were checked against it again. Look them over and move again.";
            return;
        }
        if (!CanApply() || Target is not { } target) return;
        var ticked = Rows.Where(row => row.IsTicked && row.CanMove).ToArray();
        var scans = _scans;
        var files = ticked.GroupBy(row => row.Finding.Path, StringComparer.OrdinalIgnoreCase).Select(group => (Scan: scans.First(scan => scan.Path.Equals(group.Key, StringComparison.OrdinalIgnoreCase)), Rows: group.ToArray())).ToArray();
        var open = OpenTexts(files.Select(file => file.Scan.Path));
        var stale = await Task.Run(async () =>
        {
            foreach (var (scan, _) in files)
                if ((open.TryGetValue(scan.Path, out var text) ? text : await ReadDiskAsync(scan.Path, host.Lifetime) ?? "") != scan.Text) return scan.Path;
            return null;
        });
        if (stale is not null)
        {
            IsOutOfDate = true;
            Progress = $"{Path.GetFileName(stale)} changed since the scan, so nothing was moved. Scan again.";
            return;
        }
        var options = target.Options;
        var changes = new List<FileChange>();
        // Every name goes through AddEntries, reused ones too: an entry that still holds the text is left alone, one that holds
        // other text refuses the move, and one deleted since is added back, so no reference is left pointing at nothing.
        var entries = ticked.Select(row => (row.Key, Value: row.Finding.Text)).Distinct().ToArray();
        var before = host.DocumentStore.Find(target.ResxPath)?.Content ?? await ReadDiskAsync(target.ResxPath, host.Lifetime) ?? "";
        var after = XamlLocalisePlan.AddEntries(before, entries);
        int added = ResxFile.Parse(after).Entries.Count - ResxFile.Parse(before).Entries.Count;
        if (after != before)
        {
            changes.Add(new(target.ResxPath, before, after, $"Add {added} entr{(added == 1 ? "y" : "ies")}"));
            var designerBefore = host.DocumentStore.Find(target.Info.DesignerPath)?.Content ?? await ReadDiskAsync(target.Info.DesignerPath, host.Lifetime) ?? "";
            var directory = Path.GetDirectoryName(target.ResxPath) ?? "";
            var designer = await Task.Run(() => ResxClassGenerator.Generate(ResxFile.Parse(after).Entries, options, relative => ResxEditingCoordinator.ReadLinkedText(directory, relative)));
            if (designer != designerBefore) changes.Add(new(target.Info.DesignerPath, designerBefore, designer, designerBefore.Length == 0 ? "New strongly typed class" : $"Add {added} propert{(added == 1 ? "y" : "ies")}"));
        }
        var reference = new ResourceClassReference(options.Namespace, options.ClassName, target.AssemblyName, options.IsPublic);
        var assembly = _sourceAssembly;
        var rewritten = await Task.Run(() => files.Select(file => (file.Scan, file.Rows.Length,
            Text: XamlLocalisePlan.Rewrite(file.Scan.Text, file.Rows.Select(row => new XamlLocaliseMove(row.Finding, row.Key)).ToArray(), reference, assembly))).ToArray());
        foreach (var (scan, count, text) in rewritten)
            changes.Add(new(scan.Path, scan.Text, text, $"Use {options.ClassName} for {count} text{Plural(count)}"));
        int reshaped = ticked.Count(row => row.Finding.ChangesShape);
        int reused = ticked.Count(row => row.UsesExisting);
        var warnings = new List<string>();
        if (reshaped != 0) warnings.Add($"{reshaped} text{Plural(reshaped)} written as element content become{(reshaped == 1 ? "s" : "")} an attribute of {(reshaped == 1 ? "its" : "their")} element.");
        if (reused != 0) warnings.Add($"{reused} text{Plural(reused)} already in {target.Name} use{(reused == 1 ? "s" : "")} the existing name.");
        if (await host.ReviewAndApplyAsync($"Move {ticked.Length} XAML text{Plural(ticked.Length)} to {target.Name}", changes, string.Join(Environment.NewLine, warnings)))
        {
            IsOutOfDate = true;
            IsOpen = false;
            host.ReportStatus($"Moved {ticked.Length} text{Plural(ticked.Length)} to {options.ClassName} in {rewritten.Length} file{Plural(rewritten.Length)}. Save all to write the files.");
        }
    }

    /// <summary>Closes the overlay and opens the row's file at the text.</summary>
    [RelayCommand]
    private Task GoToAsync(XamlLocaliseRowViewModel? row)
    {
        row ??= SelectedRow;
        if (row is null) return Task.CompletedTask;
        IsOpen = false;
        return host.GuardAsync(() => host.NavigateAsync(row.Finding.Path, row.Finding.Line, row.Finding.Column));
    }

    [RelayCommand]
    private void Close()
    {
        _scan?.Cancel();
        IsOpen = false;
    }
}
