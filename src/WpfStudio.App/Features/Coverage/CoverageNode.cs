using System.Collections;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.App.Behaviors;
using WpfStudio.App.Services;
using WpfStudio.Workspace.Coverage;

namespace WpfStudio.App.Features.Coverage;

public enum CoverageNodeKind { Assembly, Namespace, Type, Method }

/// <summary>A row of the coverage summary: an assembly, a namespace in it, a type, or one of the type's methods.</summary>
public sealed partial class CoverageNode : ObservableObject, ITreeRow
{
    internal CoverageNode(CoverageNodeKind kind, string name, CoverageCounts counts, string detail = "", string? path = null, int line = 0, IReadOnlyCollection<string>? files = null)
    {
        Kind = kind;
        Name = name;
        Counts = counts;
        Detail = detail;
        Path = path;
        Line = line;
        Files = files ?? [];
        IsExpanded = kind == CoverageNodeKind.Assembly;
    }

    public CoverageNodeKind Kind { get; }
    public string Name { get; }
    /// <summary>Muted text after the name: a method's parameters.</summary>
    public string Detail { get; }
    internal CoverageCounts Counts { get; }
    /// <summary>Where activating the row goes; null for a row that is not in one place, or not on this machine.</summary>
    public string? Path { get; }
    public int Line { get; }
    /// <summary>The files the row's lines are in.</summary>
    internal IReadOnlyCollection<string> Files { get; }

    /// <summary>Line coverage from 0 to 100, for the bar.</summary>
    public double Percent => Counts.Percent;
    public string PercentText => Counts.Coverable == 0 ? "" : CoverageCounts.Format(Counts.Percent);
    public string UncoveredText => Counts.Uncovered == 0 ? "" : $"{Counts.Uncovered:N0} not covered";
    public bool IsComplete => Counts.IsComplete;

    public string ToolTip => $"{Name}{Detail}\n{Counts.Covered:N0} of {Counts.Coverable:N0} lines covered ({CoverageCounts.Format(Counts.Percent)})"
        + (Counts.BranchPercent is { } branches ? $"\n{Counts.CoveredBranches:N0} of {Counts.Branches:N0} branches taken ({CoverageCounts.Format(branches)})" : "")
        + (Path is null ? "" : "\n" + Path);

    /// <summary>Every row below this one; <see cref="Children"/> are those the filter lets through, in the chosen order.</summary>
    internal List<CoverageNode> All { get; } = [];
    public BulkObservableCollection<CoverageNode> Children { get; } = [];
    IEnumerable ITreeRow.ChildRows => Children;

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}
