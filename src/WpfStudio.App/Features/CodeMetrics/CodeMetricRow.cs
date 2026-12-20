using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Core.CodeMetrics;

namespace WpfStudio.App.Features.CodeMetrics;

/// <summary>
/// One row of the metrics tree-table. The table is a flat, virtualised list of the rows that are shown; a row's children are
/// listed after it while it is expanded, indented by its level.
/// </summary>
public sealed partial class CodeMetricRow : ObservableObject
{
    private readonly Action<CodeMetricRow> _expandedChanged;
    private readonly bool _ready;

    internal CodeMetricRow(CodeMetricNode node, CodeMetricRow? parent, Action<CodeMetricRow> expandedChanged)
    {
        Node = node;
        Parent = parent;
        _expandedChanged = expandedChanged;
        Children = [.. node.Children.Select(child => new CodeMetricRow(child, this, expandedChanged))];
        // Projects and namespaces start open, so Calculate shows the types at once.
        IsExpanded = node.Level is CodeMetricLevel.Project or CodeMetricLevel.Namespace;
        _ready = true;
    }

    public CodeMetricNode Node { get; }
    public CodeMetricRow? Parent { get; }
    public IReadOnlyList<CodeMetricRow> Children { get; }
    public bool HasChildren => Children.Count > 0;

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    partial void OnIsExpandedChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowsChildren));
        if (_ready && !_quiet) _expandedChanged(this);
    }

    private bool _quiet;

    /// <summary>Shown while a filter is on because a row below it matches; the row is then listed open whatever <see cref="IsExpanded"/> says.</summary>
    [ObservableProperty]
    public partial bool IsOpenedByFilter { get; set; }

    partial void OnIsOpenedByFilterChanged(bool value) => OnPropertyChanged(nameof(ShowsChildren));

    /// <summary>Whether the rows below are listed: what the expander shows and sets. Closing a row a filter opened keeps it closed.</summary>
    public bool ShowsChildren
    {
        get => IsExpanded || IsOpenedByFilter;
        set
        {
            if (value == ShowsChildren) return;
            _quiet = true;
            try
            {
                IsOpenedByFilter = false;
                IsExpanded = value;
            }
            finally
            {
                _quiet = false;
            }
            OnPropertyChanged();
            _expandedChanged(this);
        }
    }

    public string Name => Node.Name;
    public string Kind => Node.Kind;
    public Thickness Indent => new(16 * (int)Node.Level, 0, 0, 0);
    public int MaintainabilityIndex => Node.MaintainabilityIndex;
    public int CyclomaticComplexity => Node.CyclomaticComplexity;
    public string DepthOfInheritance => Node.DepthOfInheritance?.ToString(System.Globalization.CultureInfo.CurrentCulture) ?? "";
    public int ClassCoupling => Node.ClassCoupling;
    public int SourceLines => Node.SourceLines;
    public int ExecutableLines => Node.ExecutableLines;
    public CodeMetricBand Band => Node.Band;
    /// <summary>The band in words, for the tooltip and screen readers: the colour is never the only sign.</summary>
    public string BandText => Band switch { CodeMetricBand.Good => "Good (20 to 100)", CodeMetricBand.Moderate => "Moderate (10 to 19)", _ => "Poor (below 10)" };

    public string Icon => Node.Level switch
    {
        CodeMetricLevel.Project => "Package",
        CodeMetricLevel.Namespace => "SymbolNamespace",
        CodeMetricLevel.Type => Node.Kind switch { "Interface" => "SymbolInterface", "Struct" or "Record struct" => "SymbolStruct", "Enum" => "SymbolEnum", "Delegate" => "SymbolDelegate", _ => "SymbolClass" },
        _ => Node.Kind switch { "Property" or "Indexer" => "SymbolProperty", "Event" => "SymbolEvent", "Operator" => "SymbolOperator", _ => "SymbolMethod" }
    };

    /// <summary>Why the row is marked, or null; set by the overlay from its thresholds.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsAttention))]
    public partial string? AttentionReason { get; set; }

    public bool NeedsAttention => AttentionReason is not null;

    /// <summary>What a screen reader reads for the row.</summary>
    public string AutomationName => $"{Kind} {Name}, maintainability {MaintainabilityIndex} {Band}, complexity {CyclomaticComplexity}" + (AttentionReason is { } reason ? ", " + reason : "");
}

/// <summary>One line of the Hotspots tab.</summary>
public sealed class CodeMetricHotspotRow(CodeMetricHotspot hotspot, TimeZoneInfo zone)
{
    public CodeMetricHotspot Hotspot { get; } = hotspot;
    public CodeMetricNode Node => Hotspot.Node;
    public string Name => CodeMetricExport.QualifiedName(Hotspot.Node);
    public string Kind => Hotspot.Node.Kind;
    public string Location => System.IO.Path.GetFileName(Hotspot.Node.Path) + ":" + Hotspot.Node.Line.ToString(System.Globalization.CultureInfo.CurrentCulture);
    public int Complexity => Hotspot.Node.CyclomaticComplexity;
    public int Changes => Hotspot.Changes;
    public string LastChanged { get; } = hotspot.LastChangedText(zone);
    public long Score => Hotspot.Score;
    public string AutomationName => $"{Name}, complexity {Complexity}, {Changes} changes, last {LastChanged}, score {Score}";
}

/// <summary>A choice in the Hotspots tab's period dropdown.</summary>
public sealed record CodeMetricPeriodChoice(CodeMetricPeriod Period, string Title);

/// <summary>A choice in the scope dropdown: the whole solution (no project), one project, or one file of a project.</summary>
public sealed record CodeMetricScope(string Title, string? ProjectPath, string? FilePath = null);

/// <summary>The columns the table sorts by.</summary>
public enum CodeMetricColumn { Name, Maintainability, Complexity, Depth, Coupling, SourceLines, ExecutableLines }
