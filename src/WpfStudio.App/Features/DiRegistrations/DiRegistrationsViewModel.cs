using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Services;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.DiRegistrations;

/// <summary>What the service registrations overlay needs from the shell.</summary>
public interface IDiRegistrationsHost
{
    /// <summary>The loaded solution's path, or null with nothing open; a list made for another solution is asked for again.</summary>
    string? WorkspacePath { get; }
    Task<DiRegistrationReport> FindDiRegistrationsAsync(DiRegistrationRequest request, CancellationToken token);
    Task NavigateAsync(string path, int line, int column);
    bool CopyText(string text);
    void ShowStatus(string status);
    /// <summary>The overlay opened or closed, which the designer's native preview must make room for.</summary>
    void DiRegistrationsOverlayChanged();
}

/// <summary>A choice of the project dropdown; <see cref="ProjectPath"/> is null for all projects.</summary>
public sealed record DiRegistrationProjectChoice(string Label, string? ProjectPath);

/// <summary>
/// Code > Service registrations…: the solution's dependency-injection registrations grouped by service, with a filter, a lifetime and a
/// project dropdown, the selected registration's constructor as a tree of what supplies each parameter, what asks for the service, and
/// the problems the language worker found. The list is asked for when the overlay first opens and on Refresh, never while typing:
/// the filter and dropdowns narrow the list already received. Going to a location closes the overlay and keeps the list for its return.
/// </summary>
public sealed partial class DiRegistrationsViewModel(IDiRegistrationsHost host) : ObservableObject
{
    public const string AllLifetimes = "All lifetimes";
    private DiRegistrationReport? _report;
    private string? _reportWorkspace;
    private Dictionary<int, DiRegistrationEntry> _byId = [];
    private ILookup<string, DiRegistrationUse> _uses = Array.Empty<DiRegistrationUse>().ToLookup(use => use.ServiceKey);
    private CancellationTokenSource? _search;

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    partial void OnIsOpenChanged(bool value) => host.DiRegistrationsOverlayChanged();

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>Why there is no list, or what the last search found.</summary>
    [ObservableProperty]
    public partial string Summary { get; set; } = "";

    /// <summary>A message from the worker, such as a request to restart it; shown in place of the list.</summary>
    [ObservableProperty]
    public partial string? Message { get; set; }

    public ObservableCollection<string> Limits { get; } = [];

    /// <summary>0 shows the registrations, 1 the problems.</summary>
    [ObservableProperty]
    public partial int SelectedTab { get; set; }

    // ------------------------------------------------------------------ Opening and refreshing

    /// <summary>Shows the overlay; the list is asked for the first time, or again when it was made for another solution.</summary>
    [RelayCommand]
    private async Task OpenAsync()
    {
        if (host.WorkspacePath is null)
        {
            host.ShowStatus("Open a solution or project to list its service registrations.");
            return;
        }
        IsOpen = true;
        if (_report is null || !string.Equals(_reportWorkspace, host.WorkspacePath, StringComparison.OrdinalIgnoreCase)) await RefreshAsync();
    }

    [RelayCommand]
    private void Close()
    {
        _search?.Cancel();
        IsOpen = false;
    }

    /// <summary>Asks the language worker again. A search still running is cancelled; its answer, if it comes, is dropped.</summary>
    [RelayCommand]
    private async Task RefreshAsync()
    {
        _search?.Cancel();
        var search = _search = new CancellationTokenSource();
        var workspace = host.WorkspacePath;
        IsBusy = true;
        Summary = "Reading the solution's registrations…";
        try
        {
            var report = await host.FindDiRegistrationsAsync(new(), search.Token);
            if (!ReferenceEquals(search, _search)) return;
            Show(report, workspace);
        }
        catch (OperationCanceledException) when (search.IsCancellationRequested)
        {
            if (ReferenceEquals(search, _search)) Summary = _report is null ? "Stopped." : Summary;
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or StreamJsonRpc.RemoteInvocationException or StreamJsonRpc.ConnectionLostException)
        {
            if (!ReferenceEquals(search, _search)) return;
            Message = "The language service could not list the registrations: " + exception.Message + " Restart the language service and try again.";
            Summary = "";
        }
        finally
        {
            if (ReferenceEquals(search, _search))
            {
                IsBusy = false;
                _search = null;
            }
            search.Dispose();
        }
    }

    private void Show(DiRegistrationReport report, string? workspace)
    {
        _report = report;
        _reportWorkspace = workspace;
        _byId = report.Registrations.ToDictionary(row => row.Id);
        _uses = report.Uses.ToLookup(use => use.ServiceKey, StringComparer.Ordinal);
        Message = report.Available ? null : report.Status ?? "The language service could not list the registrations.";
        Limits.Clear();
        foreach (var limit in report.Limits) Limits.Add(limit);
        var previous = SelectedProject?.ProjectPath;
        Projects = [new("All projects", null), .. report.Projects.Select(project => new DiRegistrationProjectChoice(project.Name, project.ProjectPath))];
        SelectedProject = Projects.FirstOrDefault(choice => string.Equals(choice.ProjectPath, previous, StringComparison.OrdinalIgnoreCase)) ?? Projects[0];
        BuildProblems(report);
        ApplyFilter();
        int services = report.Registrations.Where(row => row.ServiceKey.Length > 0).Select(row => row.ServiceKey).Distinct(StringComparer.Ordinal).Count();
        Summary = !report.Available ? "" : $"{Count(report.Registrations.Count, "registration")} of {Count(services, "service")}, {Count(report.Problems.Count, "problem")}"
            + $" · {report.ElapsedMilliseconds / 1000.0:0.0} s";
    }

    // ------------------------------------------------------------------ The list

    public IReadOnlyList<string> Lifetimes { get; } = [AllLifetimes, "Singleton", "Scoped", "Transient"];

    [ObservableProperty]
    public partial string SelectedLifetime { get; set; } = AllLifetimes;

    partial void OnSelectedLifetimeChanged(string value) => ApplyFilter();

    [ObservableProperty]
    public partial IReadOnlyList<DiRegistrationProjectChoice> Projects { get; private set; } = [new("All projects", null)];

    [ObservableProperty]
    public partial DiRegistrationProjectChoice? SelectedProject { get; set; }

    partial void OnSelectedProjectChanged(DiRegistrationProjectChoice? value) => ApplyFilter();

    /// <summary>Matches service and implementation names; the view sets it after a pause in typing.</summary>
    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    partial void OnFilterChanged(string value) => ApplyFilter();

    /// <summary>The visible registrations, in groups of one service each (see <see cref="DiRegistrationRow.Group"/>).</summary>
    public BulkObservableCollection<DiRegistrationRow> Rows { get; } = [];

    [ObservableProperty]
    public partial bool IsEmpty { get; set; } = true;

    [ObservableProperty]
    public partial string EmptyText { get; set; } = "";

    private void ApplyFilter()
    {
        var selected = SelectedRow?.Entry.Id;
        var rows = new List<DiRegistrationRow>();
        if (_report is not null)
        {
            var filter = Filter.Trim();
            var project = SelectedProject?.ProjectPath;
            foreach (var entry in _report.Registrations)
            {
                if (SelectedLifetime != AllLifetimes && entry.Lifetime != SelectedLifetime) continue;
                if (project is not null && !string.Equals(entry.ProjectPath, project, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(entry.CompositionProjectPath, project, StringComparison.OrdinalIgnoreCase)) continue;
                if (filter.Length > 0 && !entry.Service.Contains(filter, StringComparison.OrdinalIgnoreCase) && !entry.Implementation.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
                rows.Add(new(entry));
            }
        }
        Rows.ReplaceAll(rows);
        IsEmpty = rows.Count == 0;
        EmptyText = _report is null ? "" : _report.Registrations.Count == 0 ? "No service registrations were found in the loaded projects." : "No registration matches the filter.";
        SelectedRow = selected is { } id ? rows.FirstOrDefault(row => row.Entry.Id == id) : null;
    }

    // ------------------------------------------------------------------ Details

    [ObservableProperty]
    public partial DiRegistrationRow? SelectedRow { get; set; }

    partial void OnSelectedRowChanged(DiRegistrationRow? value)
    {
        // Lists, not arrays: the view shows a hint in place of an empty one, which it tells by ICollection.
        Parameters = value is null ? [] : value.Entry.Parameters.Select(parameter => new DiRegistrationNode(this, parameter, [value.Entry.Id])).ToList();
        UsedBy = value is null || value.Entry.ServiceKey.Length == 0 ? [] : _uses[value.Entry.ServiceKey].Select(use => new DiRegistrationUseRow(use)).ToList();
        Through = value is null ? [] : value.Entry.Through.Select(location => new DiRegistrationLink($"through {location.DisplayText}", location)).ToList();
    }

    /// <summary>The selected implementation's constructor parameters, each expandable into what supplies it.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<DiRegistrationNode> Parameters { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<DiRegistrationUseRow> UsedBy { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<DiRegistrationLink> Through { get; private set; } = [];

    internal DiRegistrationEntry? Registration(int id) => _byId.GetValueOrDefault(id);

    // ------------------------------------------------------------------ Problems

    public ObservableCollection<DiRegistrationProblemGroup> Problems { get; } = [];

    [ObservableProperty]
    public partial string ProblemsHeader { get; set; } = "Problems";

    private void BuildProblems(DiRegistrationReport report)
    {
        Problems.Clear();
        foreach (var kind in DiRegistrationProblemKinds.All)
        {
            var items = report.Problems.Where(problem => problem.Kind == kind).Select(problem => new DiRegistrationProblemRow(problem)).ToArray();
            if (items.Length > 0) Problems.Add(new(kind, items));
        }
        int real = report.Problems.Count(problem => problem.Kind != DiRegistrationProblemKinds.Unused);
        ProblemsHeader = real == 0 ? "Problems" : $"Problems ({real})";
    }

    // ------------------------------------------------------------------ Going there and copying

    /// <summary>Goes to a registration, a use, a parameter or either end of a problem; the overlay closes and keeps its list.</summary>
    [RelayCommand]
    private async Task GoToAsync(object? target)
    {
        var location = target switch
        {
            DiRegistrationRow row => row.Entry.Location,
            DiRegistrationNode node => node.Location,
            DiRegistrationUseRow use => use.Use.Location,
            DiRegistrationProblemRow problem => problem.Problem.Location,
            DiRegistrationLink link => link.Location,
            SourceLocation source => source,
            _ => null,
        };
        if (location is null) return;
        IsOpen = false;
        await host.NavigateAsync(location.Path, location.Line, location.Column);
    }

    /// <summary>Copies the visible rows as tab-separated text, with a header row, for a spreadsheet or an issue.</summary>
    [RelayCommand]
    private void CopyList()
    {
        var text = new StringBuilder("Service\tImplementation\tLifetime\tKey\tRole\tFile\tLine\tComposition\n");
        foreach (var row in Rows)
        {
            var entry = row.Entry;
            text.AppendJoin('\t', Clean(entry.Service), Clean(entry.Implementation), entry.Lifetime ?? "", Clean(entry.Key ?? ""), row.RoleText, entry.Location.Path,
                entry.Location.Line.ToString(System.Globalization.CultureInfo.InvariantCulture), Clean(entry.Composition)).Append('\n');
        }
        host.ShowStatus(host.CopyText(text.ToString()) ? $"Copied {Count(Rows.Count, "registration")}" : "Another application is using the clipboard. Try again.");
        static string Clean(string value) => value.Replace('\t', ' ').Replace('\n', ' ');
    }

    private static string Count(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";
}

/// <summary>One registration in the list.</summary>
public sealed class DiRegistrationRow(DiRegistrationEntry entry)
{
    public DiRegistrationEntry Entry { get; } = entry;

    /// <summary>The service the row is grouped under, with its key for a keyed service; code the finder cannot follow is one group.</summary>
    public string Group { get; } = entry.ServiceKey.Length == 0 ? "Registered by code that cannot be followed"
        : entry.Key is null ? entry.Service : $"{entry.Service} [key {entry.Key}]";

    public string Service => Entry.Service;
    public string Implementation => Entry.Implementation;
    public string Lifetime => Entry.Lifetime ?? "";
    public bool HasLifetime => Entry.Lifetime is not null;
    public string Where => $"{Path.GetFileName(Entry.Location.Path)}:{Entry.Location.Line}";
    public string ThroughText => Entry.Through.Count == 0 ? "" : "through " + string.Join(" → ", Entry.Through.Select(location => location.DisplayText));
    public bool IsInactive => Entry.Role is DiRegistrationRoles.Ignored or DiRegistrationRoles.Removed;

    public string RoleText => Entry.Role switch
    {
        DiRegistrationRoles.Wins => "wins for a single resolve",
        DiRegistrationRoles.Enumerable => "also returned by IEnumerable<T>",
        DiRegistrationRoles.Ignored => "not added: an earlier registration exists",
        DiRegistrationRoles.Removed => "removed by a later Replace or RemoveAll",
        DiRegistrationRoles.Unknown => "what it registers cannot be known",
        _ => "",
    };

    public string ToolTip => $"{Entry.Method} in {Entry.Composition}, {Entry.Location.Path}:{Entry.Location.Line}\n{Entry.Location.LineText}";
}

/// <summary>
/// A constructor parameter in the details tree and what supplies it. Its children are the parameters of the registration that wins for
/// it, or one node per registration for an IEnumerable; they are built when the tree asks, so a cycle only goes as deep as it is opened.
/// </summary>
public sealed class DiRegistrationNode
{
    private readonly DiRegistrationsViewModel _owner;
    private readonly IReadOnlyList<int> _path;
    private readonly IReadOnlyList<int> _registrations;

    internal DiRegistrationNode(DiRegistrationsViewModel owner, DiRegistrationParameter parameter, IReadOnlyList<int> path)
    {
        _owner = owner;
        _path = path;
        Text = $"{parameter.Type} {parameter.Name}" + (parameter.Key is null ? "" : $" [key {parameter.Key}]");
        Status = parameter.Status;
        Location = parameter.Location;
        _registrations = parameter.Registrations;
        var winner = parameter.Registrations.Count > 0 ? owner.Registration(parameter.Registrations[^1]) : null;
        Detail = parameter.Status switch
        {
            DiRegistrationStatuses.Registered when parameter.IsList => parameter.Registrations.Count == 1 ? "1 registration" : $"{parameter.Registrations.Count} registrations",
            DiRegistrationStatuses.Registered when winner is not null => $"{winner.Implementation} · {winner.Lifetime?.ToLowerInvariant() ?? "lifetime unknown"}",
            DiRegistrationStatuses.NotRegistered => "not registered",
            DiRegistrationStatuses.CannotTell => "cannot tell",
            DiRegistrationStatuses.Optional => "optional",
            _ => "supplied",
        };
        Note = parameter.Note ?? "";
        IsList = parameter.IsList;
        if (!IsList && parameter.Registrations.Count > 0 && path.Contains(parameter.Registrations[^1])) Detail += " · cycle";
    }

    private DiRegistrationNode(DiRegistrationsViewModel owner, DiRegistrationEntry registration, IReadOnlyList<int> path)
    {
        _owner = owner;
        _path = path;
        Text = registration.Implementation;
        Detail = registration.Lifetime?.ToLowerInvariant() ?? "lifetime unknown";
        Status = DiRegistrationStatuses.Registered;
        Location = registration.Location;
        _registrations = [registration.Id];
        Note = $"{registration.Method} at {Path.GetFileName(registration.Location.Path)}:{registration.Location.Line}";
    }

    public string Text { get; }
    public string Detail { get; }
    public string Status { get; }
    public string Note { get; }
    public SourceLocation? Location { get; }
    public bool IsMissing => Status == DiRegistrationStatuses.NotRegistered;
    private bool IsList { get; }

    public IReadOnlyList<DiRegistrationNode> Children => field ??= BuildChildren();

    private IReadOnlyList<DiRegistrationNode> BuildChildren()
    {
        if (_registrations.Count == 0) return [];
        // A list shows each registration; a single parameter, or a registration, shows the constructor of the one that wins.
        if (IsList)
            return [.. _registrations.Select(_owner.Registration).OfType<DiRegistrationEntry>().Select(entry => new DiRegistrationNode(_owner, entry, _path))];
        int id = _registrations[^1];
        // Coming back to a registration already on the way here is a cycle: it is not opened again.
        if (_path.Contains(id) || _owner.Registration(id) is not { } winner) return [];
        return [.. winner.Parameters.Select(parameter => new DiRegistrationNode(_owner, parameter, [.. _path, id]))];
    }
}

/// <summary>A place that asks for the selected service.</summary>
public sealed class DiRegistrationUseRow(DiRegistrationUse use)
{
    public DiRegistrationUse Use { get; } = use;
    public string Display => Use.Display + (Use.Key is null ? "" : $" [key {Use.Key}]");

    public string Kind => Use.Kind switch
    {
        DiRegistrationUseKinds.Constructor => "Constructor",
        DiRegistrationUseKinds.GetRequiredService => "GetRequiredService",
        DiRegistrationUseKinds.GetService => "GetService",
        DiRegistrationUseKinds.GetServices => "GetServices",
        DiRegistrationUseKinds.TypeOf => "typeof",
        _ => "Generic call",
    };

    public string Where => $"{Path.GetFileName(Use.Location.Path)}:{Use.Location.Line}";
}

/// <summary>A link with its words, such as the helper call a registration came through.</summary>
public sealed record DiRegistrationLink(string Text, SourceLocation Location)
{
    public string Where => $"{Path.GetFileName(Location.Path)}:{Location.Line}";
}

/// <summary>One kind of problem and its rows. "Possibly unused" starts collapsed: reflection can hide a use.</summary>
public sealed partial class DiRegistrationProblemGroup : ObservableObject
{
    public DiRegistrationProblemGroup(string kind, IReadOnlyList<DiRegistrationProblemRow> items)
    {
        Kind = kind;
        Items = items;
        Title = kind switch
        {
            DiRegistrationProblemKinds.NotRegistered => "Not registered",
            DiRegistrationProblemKinds.Captive => "Captive dependencies",
            DiRegistrationProblemKinds.Circular => "Circular",
            DiRegistrationProblemKinds.Duplicate => "Registered twice the same way",
            _ => "Possibly unused",
        } + $" ({items.Count})";
        IsExpanded = kind != DiRegistrationProblemKinds.Unused;
    }

    public string Kind { get; }
    public string Title { get; }
    public IReadOnlyList<DiRegistrationProblemRow> Items { get; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }
}

public sealed class DiRegistrationProblemRow(DiRegistrationProblem problem)
{
    public DiRegistrationProblem Problem { get; } = problem;
    public string Message => Problem.Message;
    public DiRegistrationLink Here { get; } = new($"{Path.GetFileName(problem.Location.Path)}:{problem.Location.Line}", problem.Location);
    public DiRegistrationLink? There { get; } = problem.Other is { } other ? new($"{Path.GetFileName(other.Path)}:{other.Line}", other) : null;
}
