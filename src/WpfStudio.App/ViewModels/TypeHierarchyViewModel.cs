using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Workspace;

namespace WpfStudio.App.ViewModels;

/// <summary>A row of the type hierarchy list: a type, indented under the type it hangs from.</summary>
public sealed record TypeHierarchyRow(TypeHierarchyNode Node)
{
    public string Name => Node.Name;
    public bool IsStart => Node.Relation == TypeHierarchyRelation.Self;
    /// <summary>Declared in an assembly: shown for its place in the tree, with nothing to open.</summary>
    public bool IsMetadata => Node.Location is null;
    public Thickness Indent => new(Math.Min(Node.Depth, 24) * 14, 0, 0, 0);

    public string Glyph => Node.Kind switch
    {
        "interface" => "SymbolInterface", "struct" or "record struct" => "SymbolStruct", "enum" => "SymbolEnum", "delegate" => "SymbolDelegate", _ => "SymbolClass"
    };

    /// <summary>"interface · System.Runtime" for a framework type, the kind alone for one in source.</summary>
    public string Detail => Node.Assembly is { Length: > 0 } assembly ? Node.Kind + " · " + assembly : Node.Kind;

    /// <summary>What the type asked about overrides or implements at this level, or what a derived type overrides of it.</summary>
    public string Members => Node.Members.Count == 0 ? ""
        : (Node.Relation == TypeHierarchyRelation.Interface || IsImplementation ? "implements " : "overrides ") + string.Join(", ", Node.Members);

    /// <summary>A derived row under an interface implements its members rather than overriding them.</summary>
    public bool IsImplementation { get; init; }

    public string ToolTip => Node.Location is { } location
        ? $"{Node.Name} ({Node.Kind}) in {System.IO.Path.GetFileName(location.Path)}:{location.Line}" + (location.ProjectName is { Length: > 0 } project ? $" · {project}" : "")
        : $"{Node.Name} is declared in {Node.Assembly ?? "an assembly"}, which has no source in this workspace";
}

/// <summary>
/// The type hierarchy shown in the Search pane: the rows of one answer, narrowed by a filter that keeps the rows above each match.
/// Opening a row and asking about a row's own hierarchy go back to the shell.
/// </summary>
public sealed partial class TypeHierarchyViewModel : ObservableObject
{
    private readonly IReadOnlyList<TypeHierarchyRow> _all;
    private readonly Func<TypeHierarchyRow, Task> _open;
    private readonly Func<TypeHierarchyRow, Task> _reroot;
    private readonly Action _close;

    public TypeHierarchyViewModel(TypeHierarchyResult result, Func<TypeHierarchyRow, Task> open, Func<TypeHierarchyRow, Task> reroot, Action close)
    {
        Result = result;
        _open = open;
        _reroot = reroot;
        _close = close;
        bool contract = result.Nodes.Any(node => node.Relation == TypeHierarchyRelation.Self && node.Kind == "interface");
        _all = result.Nodes.Select(node => new TypeHierarchyRow(node) { IsImplementation = contract && node.Relation == TypeHierarchyRelation.Derived }).ToArray();
        Rows = _all;
        SelectedRow = _all.FirstOrDefault(row => row.IsStart);
        Title = $"{result.Type}: {TypeHierarchyRows.Summary(result)}";
    }

    public TypeHierarchyResult Result { get; }
    public string Title { get; }

    [ObservableProperty]
    public partial IReadOnlyList<TypeHierarchyRow> Rows { get; private set; }

    [ObservableProperty]
    public partial TypeHierarchyRow? SelectedRow { get; set; }

    /// <summary>Narrows the rows to types and members containing this text, with the rows above them.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountText))]
    public partial string Filter { get; set; } = "";

    /// <summary>"12 types", or "3 of 12 types" while a filter narrows them; the type asked about counts.</summary>
    public string CountText => Rows.Count == _all.Count ? (_all.Count == 1 ? "1 type" : $"{_all.Count} types") : $"{Rows.Count} of {_all.Count} types";

    partial void OnFilterChanged(string value)
    {
        var kept = TypeHierarchyRows.Matching(Result.Nodes, value);
        Rows = kept.Count == _all.Count ? _all : kept.Select(index => _all[index]).ToArray();
        if (SelectedRow is null || !Rows.Contains(SelectedRow)) SelectedRow = Rows.FirstOrDefault(row => !row.IsStart && Matches(row, value)) ?? Rows.FirstOrDefault();
    }

    private static bool Matches(TypeHierarchyRow row, string filter) =>
        row.Name.Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase) || row.Node.Members.Any(member => member.Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase));

    [RelayCommand]
    private void ClearFilter() => Filter = "";

    /// <summary>Puts the hierarchy away, leaving the Search pane's list.</summary>
    [RelayCommand]
    private void Close() => _close();

    /// <summary>Opens the row's declaration (double-click or Enter).</summary>
    [RelayCommand]
    private Task Open(TypeHierarchyRow? row) => (row ?? SelectedRow) is { } target ? _open(target) : Task.CompletedTask;

    /// <summary>Shows the hierarchy of the row's type instead.</summary>
    [RelayCommand]
    private Task ShowHierarchyOf(TypeHierarchyRow? row) => (row ?? SelectedRow) is { } target ? _reroot(target) : Task.CompletedTask;
}
