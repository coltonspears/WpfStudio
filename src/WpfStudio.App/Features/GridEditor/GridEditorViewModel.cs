using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Xaml;

namespace WpfStudio.App.Features.GridEditor;

/// <summary>What the grid editor needs from the shell.</summary>
public interface IGridEditorHost
{
    /// <summary>The editor the command means: the active one, or the one last used before a tool pane took the focus.</summary>
    EditorViewModel? GridEditorEditor { get; }
    bool IsOpenDocument(EditorViewModel editor);
    void ShowStatus(string status);
    /// <summary>The overlay opened or closed, so the designer's native preview can step aside.</summary>
    void GridEditorOverlayChanged();
    void ReportFault(Exception fault);
}

/// <summary>
/// The question a deletion asks when the line holds children no other line holds: move them to the nearest line that is kept, delete them, or
/// keep the line.
/// </summary>
public sealed record GridEditorDeleteQuestion(GridEditorTableViewModel Table, GridEditorLineViewModel Line, IReadOnlyList<GridEditorChild> Children,
    string Question, string MoveLabel)
{
    public string DeleteLabel => Children.Count == 1 ? "Delete it" : "Delete them";
}

/// <summary>
/// Edit grid rows and columns: the Grid around the caret as two tables, Rows and Columns, edited freely and written together by Apply as one
/// undo step, with every child kept in its row and column. A preview lists what moves and the definitions that change. Apply refuses when the
/// file changed under the form; Cancel writes nothing.
/// </summary>
public sealed partial class GridEditorViewModel : ObservableObject
{
    private readonly IGridEditorHost _host;
    private readonly Dictionary<int, GridEditorOrphans> _choices = [];
    private EditorViewModel? _editor;
    private string _text = "";
    private CancellationTokenSource? _preview;
    /// <summary>The preview being planned, or the last one; Apply lets it answer first.</summary>
    private Task _previewing = Task.CompletedTask;
    private int _generation;

    public GridEditorViewModel(IGridEditorHost host)
    {
        _host = host;
        Rows = new(this, GridEditorAxis.Rows);
        Columns = new(this, GridEditorAxis.Columns);
    }

    public GridEditorTableViewModel Rows { get; }
    public GridEditorTableViewModel Columns { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    public partial bool IsOpen { get; private set; }

    partial void OnIsOpenChanged(bool value) => _host.GridEditorOverlayChanged();

    /// <summary>The Grid as it was read when the form opened; Apply checks the file still has it, to the character.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(Subtitle))]
    public partial GridEditorGrid? Grid { get; private set; }

    public string Title => Grid?.Title ?? "Grid";

    public string Subtitle => Grid is not { } grid ? "" : (grid.Children.Count switch { 0 => "No children.", 1 => "1 child.", var count => $"{count} children." })
        + " Rows and columns are numbered from 0, as Grid.Row and Grid.Column count them.";

    /// <summary>Why Apply wrote nothing, or what the edited rows and columns cannot be; empty when all is well.</summary>
    [ObservableProperty]
    public partial string Message { get; private set; } = "";

    /// <summary>What Apply would move or delete, a sentence per child.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMoves))]
    public partial IReadOnlyList<string> Moves { get; private set; } = [];

    public bool HasMoves => Moves.Count > 0;

    /// <summary>Children left where they are (their row is a binding) and forms that had to change.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> Notes { get; private set; } = [];

    /// <summary>The definitions taken away and added.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDiff))]
    public partial IReadOnlyList<GridEditorDiffLine> Diff { get; private set; } = [];

    public bool HasDiff => Diff.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewSummary))]
    public partial bool HasChanges { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewSummary))]
    public partial bool IsPlanning { get; private set; }

    public string PreviewSummary => IsPlanning ? "Working out the change…" : HasChanges ? "Apply writes this as one change; Ctrl+Z in the editor undoes it." : "Nothing changes yet.";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    public partial bool IsApplying { get; private set; }

    /// <summary>The question a deletion is waiting on; the tables are locked until it is answered.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAsking))]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    public partial GridEditorDeleteQuestion? PendingDelete { get; private set; }

    public bool IsAsking => PendingDelete is not null;

    partial void OnPendingDeleteChanged(GridEditorDeleteQuestion? value)
    {
        Rows.NotifyCommands();
        Columns.NotifyCommands();
    }

    /// <summary>
    /// Opens on the Grid around <paramref name="offset"/> (the caret when null) of <paramref name="editor"/>, or says in the status bar why not.
    /// The caret's row and column are selected; <paramref name="insertRowBelow"/> adds a row next to the caret's one first, for Ctrl+.
    /// </summary>
    public async Task OpenAsync(EditorViewModel? editor, int? offset = null, bool? insertRowBelow = null)
    {
        if (editor is not { IsXaml: true })
        {
            _host.ShowStatus("Grid rows and columns: open a XAML file and put the caret in a Grid.");
            return;
        }
        if (editor.IsReadOnly)
        {
            _host.ShowStatus("Grid rows and columns: this file is read-only.");
            return;
        }
        var text = editor.State.Content;
        var caret = offset ?? editor.State.CaretOffset;
        var read = await Task.Run(() => GridEditorReader.ReadAt(text, caret));
        if (read.Grid is not { } grid)
        {
            _host.ShowStatus("Grid rows and columns: " + read.Error);
            return;
        }
        if (!_host.IsOpenDocument(editor) || editor.State.Content != text)
        {
            _host.ShowStatus("Grid rows and columns: the file changed while it was read. Try again.");
            return;
        }

        Reset();
        _editor = editor;
        _text = text;
        Grid = grid;
        Rows.Load(grid.Rows, grid.SharedSizeGroups, grid.CaretRow);
        Columns.Load(grid.Columns, grid.SharedSizeGroups, grid.CaretColumn);
        // Rows that cannot be edited here say why in their table.
        if (insertRowBelow is { } below && Rows.CanEdit) Rows.Insert(Rows.Selected is { } selected ? Rows.Lines.IndexOf(selected) + (below ? 1 : 0) : 0);
        IsOpen = true;
        LinesChanged();
    }

    /// <summary>Cancel: closes and writes nothing.</summary>
    [RelayCommand]
    private void Cancel()
    {
        if (!IsOpen) return;
        var editor = _editor;
        Reset();
        IsOpen = false;
        // Back to the editor, its caret where it was.
        if (editor is not null && _host.IsOpenDocument(editor)) editor.Navigate(editor.State.CaretOffset);
    }

    /// <summary>Esc answers a pending question with Cancel, else closes the form.</summary>
    [RelayCommand]
    private void Escape()
    {
        if (PendingDelete is not null) PendingDelete = null;
        else Cancel();
    }

    private bool CanApply() => IsOpen && !IsApplying && PendingDelete is null;

    /// <summary>
    /// Writes every change as one undo step and closes. Refuses, and stays open, when the file changed under the form (the Grid is no longer
    /// where and what it was), when a value cannot be written, or when the file was closed.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        if (_editor is not { } editor || Grid is not { } grid) return;
        if (!_host.IsOpenDocument(editor))
        {
            Message = "The file was closed, so nothing was written.";
            return;
        }
        var text = editor.State.Content;
        var change = Change();
        GridEditorPlan plan;
        IsApplying = true;
        try
        {
            // The preview of the last change may still be on its way. It answers first: arriving after this, it would put its own
            // message, usually none, over a refusal below, and the form would stay open without saying why.
            await Task.WhenAny(_previewing);
            plan = await Task.Run(() => GridEditorPlanner.Plan(text, grid, change));
        }
        finally
        {
            IsApplying = false;
        }
        if (!IsOpen || !ReferenceEquals(Grid, grid)) return;
        if (plan.Error is { } error)
        {
            Message = error;
            return;
        }
        if (!_host.IsOpenDocument(editor) || editor.State.Content != text)
        {
            Message = GridEditorPlanner.StaleMessage;
            return;
        }
        if (!plan.HasChanges)
        {
            Cancel();
            _host.ShowStatus("Grid rows and columns: nothing to change.");
            return;
        }
        editor.ApplySteps([plan.Edits]);
        var written = editor.State.Content == plan.Text;
        Cancel();
        _host.ShowStatus(written
            ? $"{grid.Title}: rows and columns written{Count(plan.Moves.Count - plan.Deleted, "moved")}{Count(plan.Deleted, "deleted")}. Ctrl+Z undoes it."
            : $"{grid.Title}: the editor took the change differently than planned. Check the Grid, or press Ctrl+Z to undo it.");

        static string Count(int count, string what) => count switch { 0 => "", 1 => $", 1 child {what}", _ => $", {count} children {what}" };
    }

    /// <summary>Asks before deleting a line that holds children no other line holds; deletes it at once otherwise.</summary>
    internal void RequestDelete(GridEditorTableViewModel table, GridEditorLineViewModel line)
    {
        if (Grid is not { } grid || IsAsking || table.Lines.Count <= 1) return;
        var before = table.ToLines();
        var after = table.Lines.Where(other => !ReferenceEquals(other, line)).Select(other => other.ToLine()).ToArray();
        var already = GridEditorPlanner.Orphans(grid, table.Axis, before).Select(child => child.Start).ToHashSet();
        var children = GridEditorPlanner.Orphans(grid, table.Axis, after)
            .Where(child => !already.Contains(child.Start) && !(_choices.TryGetValue(child.Start, out var choice) && choice == GridEditorOrphans.Delete))
            .ToArray();
        if (children.Length == 0)
        {
            table.Remove(line);
            return;
        }

        var noun = table.Noun.ToLowerInvariant();
        var kept = after.Select(remaining => remaining.Original).OfType<int>().ToArray();
        var above = children.Count(child => kept.Any(index => index < child.Placement(table.Axis).Effective(grid.Definitions(table.Axis).Count).Index));
        var (back, forward) = table.IsRows ? ("the row above", "the row below") : ("the column on the left", "the column on the right");
        var moveLabel = "Move " + (children.Length == 1 ? "it" : "them") + " to " + (above == children.Length ? back : above == 0 ? forward : "the nearest " + noun);
        var names = string.Join(", ", children.Take(4).Select(child => child.Label)) + (children.Length > 4 ? $" and {children.Length - 4} more" : "");
        var question = children.Length == 1
            ? $"{table.Noun} {line.Position} holds {names}, which is in no other {noun}. What should happen to it?"
            : $"{table.Noun} {line.Position} holds {children.Length} children that are in no other {noun}: {names}. What should happen to them?";
        PendingDelete = new(table, line, children, question, moveLabel);
    }

    [RelayCommand]
    private void MoveOrphans() => Answer(GridEditorOrphans.MoveToNearest);

    [RelayCommand]
    private void DeleteOrphans() => Answer(GridEditorOrphans.Delete);

    [RelayCommand]
    private void KeepLine() => PendingDelete = null;

    private void Answer(GridEditorOrphans choice)
    {
        if (PendingDelete is not { } question) return;
        foreach (var child in question.Children) _choices[child.Start] = choice;
        PendingDelete = null;
        question.Table.Remove(question.Line);
    }

    /// <summary>The rows and columns as the tables hold them, with the choices made for children whose rows were deleted.</summary>
    internal GridEditorChange Change() => new(Rows.ToLines(), Columns.ToLines())
    {
        ChildOrphans = new Dictionary<int, GridEditorOrphans>(_choices),
    };

    /// <summary>A line was inserted, moved, deleted or changed: count the children again and plan the preview.</summary>
    internal void LinesChanged()
    {
        if (Grid is not { } grid || !IsOpen) return;
        var change = Change();
        var (rows, columns) = GridEditorPlanner.Counts(grid, change);
        Rows.SetCounts(rows);
        Columns.SetCounts(columns);
        _previewing = PreviewAsync(grid, change);
        _previewing.Forget(_host.ReportFault);
    }

    /// <summary>Plans on a worker against the text read when the form opened; only the newest plan is shown.</summary>
    private async Task PreviewAsync(GridEditorGrid grid, GridEditorChange change)
    {
        _preview?.Cancel();
        var cancel = _preview = new CancellationTokenSource();
        var generation = ++_generation;
        var text = _text;
        IsPlanning = true;
        try
        {
            var plan = await Task.Run(() => GridEditorPlanner.Plan(text, grid, change), cancel.Token);
            if (generation != _generation) return;
            Message = plan.Error ?? "";
            Moves = plan.Moves;
            Notes = plan.Notes;
            Diff = plan.Diff;
            HasChanges = plan.HasChanges;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        finally
        {
            if (generation == _generation) IsPlanning = false;
        }
    }

    private void Reset()
    {
        _preview?.Cancel();
        _generation++;
        _choices.Clear();
        PendingDelete = null;
        Rows.Clear();
        Columns.Clear();
        Grid = null;
        Message = "";
        Moves = [];
        Notes = [];
        Diff = [];
        HasChanges = false;
        IsPlanning = false;
        _editor = null;
        _text = "";
    }
}
