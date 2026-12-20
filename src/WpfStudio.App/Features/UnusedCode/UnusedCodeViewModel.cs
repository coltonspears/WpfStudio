using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Services;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.UnusedCode;

/// <summary>What Find unused code needs from the shell.</summary>
public interface IUnusedCodeHost
{
    WorkspaceSnapshot? Workspace { get; }
    /// <summary>The path of the active editor's document, for the Current project and Current file scopes.</summary>
    string? ActivePath { get; }
    /// <summary>Open XAML editors as they are now, saved or not.</summary>
    IReadOnlyList<XamlDocumentOverlay> OpenXamlOverlays();
    Task<UnusedCodeReport> FindUnusedCodeAsync(UnusedCodeRequest request, CancellationToken token);
    Task<WorkspaceEditResult> RemoveUnusedCodeAsync(UnusedCodeRemovalRequest request, CancellationToken token);
    /// <summary>Shows the edits in the change review and applies them only if the user accepts. True when applied.</summary>
    Task<bool> ReviewAndApplyAsync(string title, WorkspaceEditResult result);
    Task NavigateAsync(string path, int line, int column);
    bool CopyText(string text);
    Task<IReadOnlyList<string>> LoadIgnoredAsync(string workspacePath, CancellationToken token);
    Task SaveIgnoredAsync(string workspacePath, IReadOnlyList<string> keys, CancellationToken token);
    void ShowStatus(string status);
    /// <summary>The overlay opened or closed, which the designer's native preview must make room for.</summary>
    void UnusedCodeOverlayChanged();
}

public enum UnusedCodeScope { Solution, Project, File }

public sealed record UnusedCodeScopeChoice(UnusedCodeScope Scope, string Text);

/// <summary>A line of the results list: a group, project or file heading, or a finding.</summary>
public abstract class UnusedCodeListRow : ObservableObject
{
    public abstract int Level { get; }
    /// <summary>The left margin that shows the row's depth.</summary>
    public System.Windows.Thickness Indent => new(Level * 16, 0, 0, 0);
}

/// <summary>A heading that folds what is under it: Unused, Only tests use or Probably unused, then a project, then a file.</summary>
public sealed class UnusedCodeHeaderRow(string key, int level, string title, string? detail, int count, bool expanded, string icon) : UnusedCodeListRow
{
    public string Key { get; } = key;
    public override int Level { get; } = level;
    public string Title { get; } = title;
    public string? Detail { get; } = detail;
    public int Count { get; } = count;
    public bool IsExpanded { get; } = expanded;
    public string Icon { get; } = icon;
    public string Chevron => IsExpanded ? "ChevronDown" : "ChevronRight";
    public string AutomationName => $"{Title}, {Count} {(Count == 1 ? "declaration" : "declarations")}, {(IsExpanded ? "expanded" : "collapsed")}";
}

/// <summary>One declaration Find unused code reported.</summary>
public sealed partial class UnusedCodeRow(UnusedCodeFinding finding) : UnusedCodeListRow
{
    public UnusedCodeFinding Finding { get; } = finding;
    public override int Level => 3;
    public string Icon => UnusedCodeViewModel.IconOf(Finding);
    public string Display => Finding.Display;
    public string Container => Finding.Container.Length == 0 ? "" : "in " + Finding.Container;
    public string Accessibility => Finding.Accessibility;
    /// <summary>The reason, and for a probable finding where the name was seen.</summary>
    public string Reason => Finding.Where is { Length: > 0 } where ? $"{Finding.Reason} ({where})" : Finding.Reason;
    public bool IsProbable => Finding.Group == UnusedCodeGroups.Probably;
    public bool CanRemove => Finding.CanRemove;

    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    [ObservableProperty]
    public partial bool IsIgnored { get; set; }

    public string AutomationName => $"{Finding.Kind} {Display} {Container}, {Accessibility}. {Reason}";
}

/// <summary>
/// Code > Find unused code…: lists the types and members nothing in the solution's C# or XAML uses. The search runs in the language
/// worker one project at a time, so it shows progress and can stop; every project of one search is judged against the same snapshot.
/// The results are grouped by how sure the finding is (Unused, Only tests use, Probably unused), then by project and file. Removal goes
/// through the change review and writes nothing before it is accepted; ignored declarations are kept per workspace in the profile.
/// </summary>
public sealed partial class UnusedCodeViewModel : ObservableObject
{
    private static readonly string[] GroupOrder = [UnusedCodeGroups.Unused, UnusedCodeGroups.TestsOnly, UnusedCodeGroups.Probably];
    private readonly IUnusedCodeHost _host;
    private readonly HashSet<string> _collapsed = ["g:" + UnusedCodeGroups.Probably];
    private readonly HashSet<string> _ignored = new(StringComparer.Ordinal);
    private List<UnusedCodeRow> _all = [];
    private string? _ignoredFor;
    private UnusedCodeSettings? _searchedWith;

    public UnusedCodeViewModel(IUnusedCodeHost host)
    {
        _host = host;
        Scopes = [new(UnusedCodeScope.Solution, "Whole solution"), new(UnusedCodeScope.Project, "Current project"), new(UnusedCodeScope.File, "Current file")];
        Scope = Scopes[0];
    }

    // ------------------------------------------------------------------ The overlay

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    partial void OnIsOpenChanged(bool value) => _host.UnusedCodeOverlayChanged();

    /// <summary>Opens the overlay with the last results, if there are any.</summary>
    public void Open() => IsOpen = true;

    [RelayCommand]
    private void Close()
    {
        if (FindCommand.IsRunning) FindCancelCommand.Execute(null);
        IsOpen = false;
    }

    // ------------------------------------------------------------------ Scope and options

    public IReadOnlyList<UnusedCodeScopeChoice> Scopes { get; }

    [ObservableProperty]
    public partial UnusedCodeScopeChoice Scope { get; set; }

    [ObservableProperty]
    public partial bool ApplicationPublicMembers { get; set; } = true;

    [ObservableProperty]
    public partial bool LibraryPublicMembers { get; set; }

    [ObservableProperty]
    public partial bool EnumMembers { get; set; }

    [ObservableProperty]
    public partial bool TestOnly { get; set; } = true;

    partial void OnApplicationPublicMembersChanged(bool value) => OptionsChanged();
    partial void OnLibraryPublicMembersChanged(bool value) => OptionsChanged();
    partial void OnEnumMembersChanged(bool value) => OptionsChanged();
    partial void OnTestOnlyChanged(bool value) => OptionsChanged();
    private UnusedCodeSettings Settings => new(ApplicationPublicMembers, LibraryPublicMembers, EnumMembers, TestOnly);

    /// <summary>Set when the options no longer match the ones the listed results were found with.</summary>
    [ObservableProperty]
    public partial string? OptionsNote { get; set; }

    private void OptionsChanged() => OptionsNote = _searchedWith is { } used && used != Settings ? "The options changed since this list was made. Find again to use them." : null;

    // ------------------------------------------------------------------ Finding

    [ObservableProperty]
    public partial string Progress { get; set; } = "";

    [ObservableProperty]
    public partial double ProgressValue { get; set; }

    [ObservableProperty]
    public partial string Summary { get; set; } = "Choose a scope and press Find. Nothing is changed until you remove something and accept the review.";

    [ObservableProperty]
    public partial string? Error { get; set; }

    /// <summary>What may have been missed: XAML or projects the worker could not read, or a list cut short.</summary>
    [ObservableProperty]
    public partial string? Limits { get; set; }

    [ObservableProperty]
    public partial bool HasResults { get; set; }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task FindAsync(CancellationToken token)
    {
        Error = null;
        if (_host.Workspace is not { } workspace)
        {
            Error = "Open a solution or project to look for unused code.";
            return;
        }
        var projects = workspace.Projects.Where(project => project.ProjectPath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .DistinctBy(project => Path.GetFullPath(project.ProjectPath), StringComparer.OrdinalIgnoreCase).ToArray();
        string? file = null;
        if (Scope.Scope != UnusedCodeScope.Solution)
        {
            var active = _host.ActivePath;
            var owner = active is null ? null : projects.FirstOrDefault(project => project.Files.Any(item => item.Path.Equals(active, StringComparison.OrdinalIgnoreCase)));
            if (owner is null)
            {
                Error = Scope.Scope == UnusedCodeScope.File ? "Open a C# file of the loaded solution to check it." : "Open a file of a C# project to check that project.";
                return;
            }
            if (Scope.Scope == UnusedCodeScope.File)
            {
                if (!active!.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                {
                    Error = "The current file is not a C# file. Choose a C# file, or check its project.";
                    return;
                }
                file = active;
            }
            projects = [owner];
        }
        if (projects.Length == 0)
        {
            Error = "The loaded solution has no C# project.";
            return;
        }

        await LoadIgnoredAsync(workspace.Path, token);
        CheckChanged();
        var settings = Settings;
        var overlays = _host.OpenXamlOverlays();
        string runId = Guid.NewGuid().ToString("N");
        var reports = new UnusedCodeReport?[projects.Length];
        int done = 0;
        Progress = $"Checking 0 of {Count(projects.Length, "project")}…";
        ProgressValue = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // The first request reads the solution and its XAML once for the run; the rest wait for that and then run side by side.
        using var gate = new SemaphoreSlim(Math.Max(1, Environment.ProcessorCount - 1));
        var failures = new List<string>();
        async Task AskAsync(int index)
        {
            await gate.WaitAsync(token);
            try
            {
                token.ThrowIfCancellationRequested();
                reports[index] = await _host.FindUnusedCodeAsync(new(runId, projects[index].ProjectPath, file, settings, overlays, RunSize: projects.Length), token);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                lock (failures) failures.Add($"{projects[index].Name}: {exception.Message}");
            }
            finally
            {
                gate.Release();
                int finished = Interlocked.Increment(ref done);
                Progress = $"Checking {finished} of {Count(projects.Length, "project")}…";
                ProgressValue = (double)finished / projects.Length;
            }
        }
        bool stopped = false;
        try
        {
            await Task.WhenAll(projects.Select((_, index) => AskAsync(index)));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            stopped = true;
        }
        Progress = "";

        var accepted = reports.OfType<UnusedCodeReport>().Where(report => report.Accepted).ToArray();
        var refusals = reports.OfType<UnusedCodeReport>().Where(report => !report.Accepted && report.Status is not null).Select(report => report.Status!).Distinct().ToArray();
        // A file shared by two projects is reported by both: it is listed once.
        _all = [.. accepted.SelectMany(report => report.Findings)
            .DistinctBy(finding => (finding.Key, finding.Path.ToUpperInvariant(), finding.Start))
            .Select(finding => new UnusedCodeRow(finding) { IsIgnored = _ignored.Contains(finding.Key) })];
        _searchedWith = settings;
        OptionsNote = null;
        HasResults = accepted.Length > 0;
        var limits = accepted.SelectMany(report => report.Limits).Concat(failures).Concat(refusals).Distinct().Take(8).ToList();
        if (accepted.Any(report => report.Truncated)) limits.Insert(0, "The list was cut short: only the first findings of each project are shown.");
        Limits = limits.Count == 0 ? null : string.Join(Environment.NewLine, limits);
        if (accepted.Length == 0 && !stopped) Error = refusals.FirstOrDefault() ?? failures.FirstOrDefault() ?? "Nothing could be checked.";
        Summary = (stopped ? $"Stopped after {accepted.Length} of {Count(projects.Length, "project")}. " : "") + Describe(accepted.Length, clock.Elapsed);
        Refresh();
        _host.ShowStatus("Find unused code: " + Summary);
    }

    private string Describe(int projects, TimeSpan elapsed)
    {
        int unused = _all.Count(row => row.Finding.Group == UnusedCodeGroups.Unused), tests = _all.Count(row => row.Finding.Group == UnusedCodeGroups.TestsOnly);
        int probable = _all.Count(row => row.IsProbable);
        string seconds = elapsed.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture);
        if (_all.Count == 0) return $"Nothing unused found in {Count(projects, "project")} ({seconds} s).";
        var parts = new List<string> { $"{unused} unused" };
        if (tests > 0) parts.Add($"{tests} used only by tests");
        if (probable > 0) parts.Add($"{probable} probably unused");
        return $"{string.Join(", ", parts)} in {Count(projects, "project")} ({seconds} s).";
    }

    // ------------------------------------------------------------------ The list

    public BulkObservableCollection<UnusedCodeListRow> Rows { get; } = [];

    [ObservableProperty]
    public partial UnusedCodeListRow? SelectedRow { get; set; }

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    [ObservableProperty]
    public partial bool ShowTypes { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowMethods { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowProperties { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowFields { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowEvents { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowIgnored { get; set; }

    [ObservableProperty]
    public partial int IgnoredCount { get; set; }

    /// <summary>How many findings pass the filter and kind toggles, collapsed groups included.</summary>
    [ObservableProperty]
    public partial int ListedCount { get; set; }

    partial void OnFilterChanged(string value) => Refresh();
    partial void OnShowTypesChanged(bool value) => Refresh();
    partial void OnShowMethodsChanged(bool value) => Refresh();
    partial void OnShowPropertiesChanged(bool value) => Refresh();
    partial void OnShowFieldsChanged(bool value) => Refresh();
    partial void OnShowEventsChanged(bool value) => Refresh();
    partial void OnShowIgnoredChanged(bool value) => Refresh();

    /// <summary>The findings the filter, the kind toggles and the ignore list let through, whether or not their group is folded.</summary>
    public IReadOnlyList<UnusedCodeRow> Listed => [.. _all.Where(Passes)];

    private bool Passes(UnusedCodeRow row)
    {
        if (row.IsIgnored && !ShowIgnored) return false;
        bool kind = row.Finding.Kind switch
        {
            UnusedCodeKinds.Type => ShowTypes,
            UnusedCodeKinds.Method => ShowMethods,
            UnusedCodeKinds.Property => ShowProperties,
            UnusedCodeKinds.Event => ShowEvents,
            _ => ShowFields,
        };
        if (!kind) return false;
        if (Filter.Trim() is not { Length: > 0 } text) return true;
        return row.Display.Contains(text, StringComparison.OrdinalIgnoreCase) || row.Finding.Container.Contains(text, StringComparison.OrdinalIgnoreCase)
            || row.Reason.Contains(text, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(row.Finding.Path).Contains(text, StringComparison.OrdinalIgnoreCase);
    }

    private void Refresh()
    {
        IgnoredCount = _all.Count(row => row.IsIgnored);
        var listed = _all.Where(Passes).ToArray();
        ListedCount = listed.Length;
        var rows = new List<UnusedCodeListRow>();
        foreach (var group in GroupOrder)
        {
            var inGroup = listed.Where(row => row.Finding.Group == group).ToArray();
            if (inGroup.Length == 0) continue;
            string groupKey = "g:" + group;
            bool groupOpen = !_collapsed.Contains(groupKey);
            rows.Add(new UnusedCodeHeaderRow(groupKey, 0, GroupTitle(group), GroupDetail(group), inGroup.Length, groupOpen, GroupIcon(group)));
            if (!groupOpen) continue;
            foreach (var project in inGroup.GroupBy(row => row.Finding.ProjectPath, StringComparer.OrdinalIgnoreCase).OrderBy(project => project.First().Finding.ProjectName, StringComparer.OrdinalIgnoreCase))
            {
                string projectKey = groupKey + "|" + project.Key.ToUpperInvariant();
                bool projectOpen = !_collapsed.Contains(projectKey);
                rows.Add(new UnusedCodeHeaderRow(projectKey, 1, project.First().Finding.ProjectName, null, project.Count(), projectOpen, "Package"));
                if (!projectOpen) continue;
                string folder = Path.GetDirectoryName(project.Key) ?? "";
                foreach (var file in project.GroupBy(row => row.Finding.Path, StringComparer.OrdinalIgnoreCase).OrderBy(file => file.Key, StringComparer.OrdinalIgnoreCase))
                {
                    string fileKey = projectKey + "|" + file.Key.ToUpperInvariant();
                    bool fileOpen = !_collapsed.Contains(fileKey);
                    string relative = folder.Length > 0 ? Path.GetRelativePath(folder, file.Key) : Path.GetFileName(file.Key);
                    rows.Add(new UnusedCodeHeaderRow(fileKey, 2, relative, null, file.Count(), fileOpen, "File"));
                    if (fileOpen) rows.AddRange(file.OrderBy(row => row.Finding.Start));
                }
            }
        }
        var selected = SelectedRow;
        Rows.ReplaceAll(rows);
        SelectedRow = selected is UnusedCodeRow row && rows.Contains(row) ? row
            : selected is UnusedCodeHeaderRow header ? rows.OfType<UnusedCodeHeaderRow>().FirstOrDefault(item => item.Key == header.Key) : null;
        RemoveCommand.NotifyCanExecuteChanged();
        IgnoreCommand.NotifyCanExecuteChanged();
        CopyListCommand.NotifyCanExecuteChanged();
    }

    private static string GroupTitle(string group) => group switch
    {
        UnusedCodeGroups.Unused => "Unused",
        UnusedCodeGroups.TestsOnly => "Only tests use",
        _ => "Probably unused",
    };

    private static string GroupDetail(string group) => group switch
    {
        UnusedCodeGroups.Unused => "Nothing in the solution's C# or XAML uses these",
        UnusedCodeGroups.TestsOnly => "Only test projects refer to these",
        _ => "Their names appear where a use could not be proven or ruled out: check before removing",
    };

    private static string GroupIcon(string group) => group switch
    {
        UnusedCodeGroups.Unused => "Trash",
        UnusedCodeGroups.TestsOnly => "Flask",
        _ => "Warning",
    };

    internal static string IconOf(UnusedCodeFinding finding) => finding.Kind switch
    {
        UnusedCodeKinds.Type => finding.TypeKind switch
        {
            "Interface" => "SymbolInterface",
            "Struct" => "SymbolStruct",
            "Enum" => "SymbolEnum",
            "Delegate" => "SymbolDelegate",
            _ => "SymbolClass",
        },
        UnusedCodeKinds.Method => "SymbolMethod",
        UnusedCodeKinds.Property => "SymbolProperty",
        UnusedCodeKinds.Event => "SymbolEvent",
        UnusedCodeKinds.EnumMember => "SymbolEnumMember",
        _ => "SymbolField",
    };

    /// <summary>Enter or a double-click: a heading folds or unfolds, a finding opens its declaration and the list stays as it is.</summary>
    [RelayCommand]
    private async Task ActivateAsync(object? item)
    {
        switch (item)
        {
            case UnusedCodeHeaderRow header:
                Toggle(header);
                break;
            case UnusedCodeRow row:
                IsOpen = false;
                await _host.NavigateAsync(row.Finding.Path, row.Finding.Line, row.Finding.Column);
                break;
        }
    }

    [RelayCommand]
    private void Toggle(UnusedCodeHeaderRow? header)
    {
        if (header is null) return;
        if (!_collapsed.Remove(header.Key)) _collapsed.Add(header.Key);
        SelectedRow = header;
        Refresh();
    }

    /// <summary>What Remove and Ignore act on: the checked findings in the list, or else the selected one.</summary>
    private IReadOnlyList<UnusedCodeRow> Targets()
    {
        var listed = _all.Where(Passes).ToArray();
        var checkedRows = listed.Where(row => row.IsChecked).ToArray();
        return checkedRows.Length > 0 ? checkedRows : SelectedRow is UnusedCodeRow selected && listed.Contains(selected) ? [selected] : [];
    }

    private bool CanAct() => !FindCommand.IsRunning && !RemoveCommand.IsRunning && (_all.Any(row => row.IsChecked) || SelectedRow is UnusedCodeRow);

    /// <summary>Re-evaluates Remove and Ignore after a row's check box changes.</summary>
    [RelayCommand]
    private void CheckChanged()
    {
        RemoveCommand.NotifyCanExecuteChanged();
        IgnoreCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedRowChanged(UnusedCodeListRow? value) => CheckChanged();

    // ------------------------------------------------------------------ Remove

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task RemoveAsync()
    {
        Error = null;
        var targets = Targets();
        var removable = targets.Where(row => row.CanRemove).ToArray();
        if (removable.Length == 0)
        {
            Error = targets.Count == 0 ? "Check the declarations to remove, or select one." : "These cannot be removed here: tests or assignments still refer to them. Open them to change the code by hand.";
            return;
        }
        WorkspaceEditResult result;
        try
        {
            result = await _host.RemoveUnusedCodeAsync(new([.. removable.Select(row => new UnusedCodeTarget(row.Finding.Path, row.Finding.Start, row.Finding.Name, row.Finding.Kind))]), CancellationToken.None);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Error = exception.Message;
            return;
        }
        if (result.Documents.Count == 0)
        {
            Error = result.Warnings.Count > 0 ? string.Join(Environment.NewLine, result.Warnings) : "Nothing to remove.";
            return;
        }
        string title = removable.Length == 1 ? $"Remove unused {removable[0].Finding.Kind.ToLowerInvariant()} {removable[0].Finding.Name}" : $"Remove {removable.Length} unused declarations";
        if (!await _host.ReviewAndApplyAsync(title, result))
        {
            _host.ShowStatus("Nothing was removed.");
            return;
        }
        // A removed type takes its members with it.
        var removedTypes = removable.Where(row => row.Finding.Kind == UnusedCodeKinds.Type).Select(row => row.Finding).ToArray();
        _all.RemoveAll(row => removable.Contains(row) || removedTypes.Any(type => Inside(row.Finding, type)));
        Refresh();
        int skipped = targets.Count - removable.Length;
        Summary = $"Removed {Count(removable.Length, "declaration")}{(skipped > 0 ? $"; {skipped} could not be removed here" : "")}. Find again to see what that leaves unused.";
        _host.ShowStatus(Summary);

        static bool Inside(UnusedCodeFinding member, UnusedCodeFinding type) => member.Path.Equals(type.Path, StringComparison.OrdinalIgnoreCase)
            && member.Key != type.Key && (member.Container == type.Display || member.Container.StartsWith(type.Display + ".", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ Ignore and copy

    /// <summary>Ignores the targets, or stops ignoring them when they all are already.</summary>
    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task IgnoreAsync()
    {
        var targets = Targets();
        if (targets.Count == 0 || _host.Workspace is not { } workspace) return;
        bool ignore = targets.Any(row => !row.IsIgnored);
        foreach (var row in targets)
        {
            row.IsIgnored = ignore;
            row.IsChecked = false;
            if (ignore) _ignored.Add(row.Finding.Key); else _ignored.Remove(row.Finding.Key);
        }
        Refresh();
        try
        {
            await _host.SaveIgnoredAsync(workspace.Path, [.. _ignored.Order(StringComparer.Ordinal)], CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Error = "The ignore list could not be saved: " + exception.Message;
        }
        _host.ShowStatus(ignore ? $"Ignoring {Count(targets.Count, "declaration")} in this workspace" : $"No longer ignoring {Count(targets.Count, "declaration")}");
    }

    private async Task LoadIgnoredAsync(string workspacePath, CancellationToken token)
    {
        if (string.Equals(_ignoredFor, workspacePath, StringComparison.OrdinalIgnoreCase)) return;
        _ignored.Clear();
        try
        {
            _ignored.UnionWith(await _host.LoadIgnoredAsync(workspacePath, token));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Error = "The ignore list could not be read: " + exception.Message;
        }
        _ignoredFor = workspacePath;
    }

    private bool CanCopyList() => ListedCount > 0;

    /// <summary>Copies the listed findings, folded groups included, as tab-separated text with a heading line.</summary>
    [RelayCommand(CanExecute = nameof(CanCopyList))]
    private void CopyList()
    {
        var text = new StringBuilder("Group\tProject\tFile\tLine\tKind\tName\tContainer\tAccessibility\tReason").AppendLine();
        foreach (var group in GroupOrder)
            foreach (var row in Listed.Where(row => row.Finding.Group == group).OrderBy(row => row.Finding.ProjectName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.Finding.Path, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.Finding.Start))
            {
                var finding = row.Finding;
                text.AppendJoin('\t', GroupTitle(group), finding.ProjectName, finding.Path, finding.Line, finding.Kind, Clean(finding.Display), Clean(finding.Container),
                    finding.Accessibility, Clean(row.Reason)).AppendLine();
            }
        _host.ShowStatus(_host.CopyText(text.ToString()) ? $"Copied {Count(ListedCount, "row")}" : "Another application is using the clipboard. Try again.");

        static string Clean(string value) => value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    }

    private static string Count(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";
}
