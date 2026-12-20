using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.Xaml;

namespace WpfStudio.App.Features.GridEditor;

/// <summary>
/// The Rows or the Columns table of the form: the lines in their new order, the selected one, and the buttons that insert, move and delete.
/// Deleting a line whose children no other line holds asks first, through <see cref="GridEditorViewModel"/>.
/// </summary>
public sealed partial class GridEditorTableViewModel : ObservableObject
{
    private readonly GridEditorViewModel _owner;

    public GridEditorTableViewModel(GridEditorViewModel owner, GridEditorAxis axis)
    {
        _owner = owner;
        Axis = axis;
        Lines.CollectionChanged += (_, _) => NotifyCommands();
    }

    public GridEditorAxis Axis { get; }
    public bool IsRows => Axis == GridEditorAxis.Rows;
    public string Title => IsRows ? "Rows" : "Columns";
    public string Noun => IsRows ? "Row" : "Column";
    public string MinHeader => IsRows ? "Min height" : "Min width";
    public string MaxHeader => IsRows ? "Max height" : "Max width";
    public string InsertBeforeLabel => IsRows ? "Insert above" : "Insert before";
    public string InsertAfterLabel => IsRows ? "Insert below" : "Insert after";
    public string MoveBackLabel => IsRows ? "Move up" : "Move left";
    public string MoveForwardLabel => IsRows ? "Move down" : "Move right";
    public string MoveBackIcon => IsRows ? "ArrowUp" : "ArrowLeft";
    public string MoveForwardIcon => IsRows ? "ArrowDown" : "ArrowRight";
    private string Selection => IsRows ? "the selected row" : "the selected column";
    public string InsertBeforeTip => $"{InsertBeforeLabel} {Selection}, the same size (Shift+Insert)";
    public string InsertAfterTip => $"{InsertAfterLabel} {Selection}, the same size (Insert)";
    public string MoveBackTip => $"{MoveBackLabel}: its children go with it (Alt+Up)";
    public string MoveForwardTip => $"{MoveForwardLabel}: its children go with it (Alt+Down)";
    public string DeleteTip => $"Delete {Selection}; if children are only in it, you are asked what happens to them (Delete)";

    public ObservableCollection<GridEditorLineViewModel> Lines { get; } = [];

    [ObservableProperty]
    public partial GridEditorLineViewModel? Selected { get; set; }

    partial void OnSelectedChanged(GridEditorLineViewModel? value) => NotifyCommands();

    /// <summary>Why these definitions cannot be changed here; null when they can.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    public partial string? Problem { get; private set; }

    public bool CanEdit => Problem is null;

    /// <summary>The shared size groups the file already uses, for the dropdowns.</summary>
    public IReadOnlyList<string> Groups { get; private set; } = [];

    internal void Load(GridEditorDefinitions definitions, IReadOnlyList<string> groups, int? caret)
    {
        Groups = groups;
        Problem = definitions.Problem;
        Lines.Clear();
        foreach (var definition in definitions.Items) Lines.Add(new(this, definition));
        Renumber();
        Selected = Lines.Count == 0 ? null : Lines[Math.Clamp(caret ?? 0, 0, Lines.Count - 1)];
    }

    internal void Clear()
    {
        Selected = null;
        Lines.Clear();
        Problem = null;
    }

    internal IReadOnlyList<GridEditorLine> ToLines() => [.. Lines.Select(line => line.ToLine())];

    [RelayCommand(CanExecute = nameof(CanInsert))]
    private void InsertBefore() => Insert(Selected is { } selected ? Lines.IndexOf(selected) : 0);

    [RelayCommand(CanExecute = nameof(CanInsert))]
    private void InsertAfter() => Insert(Selected is { } selected ? Lines.IndexOf(selected) + 1 : Lines.Count);

    private bool CanInsert() => CanEdit && !_owner.IsAsking;

    /// <summary>Adds a line at <paramref name="at"/>, sized like the selected one (Auto stays Auto), and selects it.</summary>
    internal void Insert(int at)
    {
        if (!CanEdit) return;
        var near = Selected?.Size;
        var line = new GridEditorLineViewModel(this, null, near is { Kind: GridEditorSizeKind.Auto or GridEditorSizeKind.Star or GridEditorSizeKind.Pixel } ? near : GridEditorSize.OneStar);
        Lines.Insert(Math.Clamp(at, 0, Lines.Count), line);
        Selected = line;
        Structure();
    }

    [RelayCommand(CanExecute = nameof(CanMoveBack))]
    private void MoveBack() => Move(-1);

    private bool CanMoveBack() => CanEdit && !_owner.IsAsking && Selected is { } selected && Lines.IndexOf(selected) > 0;

    [RelayCommand(CanExecute = nameof(CanMoveForward))]
    private void MoveForward() => Move(1);

    private bool CanMoveForward() => CanEdit && !_owner.IsAsking && Selected is { } selected && Lines.IndexOf(selected) is var index && index >= 0 && index < Lines.Count - 1;

    private void Move(int by)
    {
        if (Selected is not { } selected) return;
        var index = Lines.IndexOf(selected);
        var target = index + by;
        if (index < 0 || target < 0 || target >= Lines.Count) return;
        Lines.Move(index, target);
        Selected = selected;
        Structure();
    }

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Delete()
    {
        if (Selected is { } selected) _owner.RequestDelete(this, selected);
    }

    private bool CanDelete() => CanEdit && !_owner.IsAsking && Selected is not null && Lines.Count > 1;

    /// <summary>Takes the line out, selecting the one that takes its place.</summary>
    internal void Remove(GridEditorLineViewModel line)
    {
        var index = Lines.IndexOf(line);
        if (index < 0) return;
        Lines.RemoveAt(index);
        Selected = Lines.Count == 0 ? null : Lines[Math.Min(index, Lines.Count - 1)];
        Structure();
    }

    internal void LineChanged() => _owner.LinesChanged();

    internal void NotifyCommands()
    {
        InsertBeforeCommand.NotifyCanExecuteChanged();
        InsertAfterCommand.NotifyCanExecuteChanged();
        MoveBackCommand.NotifyCanExecuteChanged();
        MoveForwardCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }

    private void Structure()
    {
        Renumber();
        _owner.LinesChanged();
    }

    private void Renumber()
    {
        for (var i = 0; i < Lines.Count; i++) Lines[i].Position = i;
    }

    internal void SetCounts(int[] counts)
    {
        for (var i = 0; i < Lines.Count && i < counts.Length; i++) Lines[i].ChildCount = counts[i];
    }
}
