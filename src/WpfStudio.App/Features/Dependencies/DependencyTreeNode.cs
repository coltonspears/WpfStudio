using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Core.Projects.Dependencies;

namespace WpfStudio.App.Features.Dependencies;

public enum DependencyNodeKind
{
    /// <summary>A project of the solution, at the top of the tree.</summary>
    Project,
    /// <summary>A reference the project file makes itself: these get a verdict and can be removed.</summary>
    Reference,
    /// <summary>A package or project that a reference brings in.</summary>
    Transitive,
}

/// <summary>
/// A row of the dependency tree. Its children are made the first time the tree asks for them, which it does as a row is shown,
/// so a graph of thousands of packages costs only the rows the user opens.
/// </summary>
public sealed partial class DependencyTreeNode : ObservableObject
{
    private readonly Func<DependencyTreeNode, IReadOnlyList<DependencyTreeNode>>? _expand;
    private IReadOnlyList<DependencyTreeNode>? _children;

    public DependencyTreeNode(DependencyNodeKind kind, string name, string projectPath, Func<DependencyTreeNode, IReadOnlyList<DependencyTreeNode>>? expand = null)
    {
        Kind = kind;
        Name = name;
        ProjectPath = projectPath;
        _expand = expand;
    }

    public DependencyNodeKind Kind { get; }
    public string Name { get; }
    /// <summary>The project this row belongs to.</summary>
    public string ProjectPath { get; }
    /// <summary>For a reference, its entry in the project's report.</summary>
    public ProjectDependencyEntry? Entry { get; private set; }

    /// <summary>The glyph shown before the name: a project or a package.</summary>
    public string Icon { get; init; } = "Package";

    [ObservableProperty]
    public partial string Detail { get; set; } = "";

    /// <summary>For a project, set when its graph is missing or out of date or it could not be checked; <see cref="Reason"/> says which.</summary>
    [ObservableProperty]
    public partial bool HasWarning { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Badge), nameof(IsUnused), nameof(IsUnknown))]
    public partial DependencyVerdict Verdict { get; set; }

    /// <summary>Why the verdict is what it is, or for a project what kept it from being checked.</summary>
    [ObservableProperty]
    public partial string? Reason { get; set; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Set while the language worker checks this project.</summary>
    [ObservableProperty]
    public partial bool IsChecking { get; set; }

    public string? Badge => Verdict switch { DependencyVerdict.AppearsUnused => "appears unused", DependencyVerdict.CannotTell => "cannot tell", _ => null };
    public bool IsUnused => Verdict == DependencyVerdict.AppearsUnused;
    public bool IsUnknown => Verdict == DependencyVerdict.CannotTell;

    /// <summary>Raised when the row is selected, so the view model can show its details.</summary>
    public event EventHandler? Selected;

    partial void OnIsSelectedChanged(bool value)
    {
        if (value) Selected?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<DependencyTreeNode> Children => _children ??= _expand?.Invoke(this) ?? [];
    /// <summary>The children made so far, without making them.</summary>
    public IReadOnlyList<DependencyTreeNode> MadeChildren => _children ?? [];

    /// <summary>Shows a reference's entry: its version, frameworks and verdict.</summary>
    public void Show(ProjectDependencyEntry entry)
    {
        Entry = entry;
        Detail = entry.Frameworks.Count > 1 ? $"{entry.Version}  ({string.Join(", ", entry.Frameworks)})" : entry.Version;
        Verdict = entry.Verdict;
        Reason = entry.Reason;
    }

    public override string ToString() => Name;
}
