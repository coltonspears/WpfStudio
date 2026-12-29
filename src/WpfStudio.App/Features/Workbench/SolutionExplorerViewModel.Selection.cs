using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Features.Workbench;

/// <summary>
/// Several files and folders selected at once. The tree itself knows one selected row, which stays <see cref="SelectedNode"/>; the
/// others are marked beside it. Selecting a row in any other way ends it.
/// </summary>
public sealed partial class SolutionExplorerViewModel
{
    private List<ExplorerNode> _marked = [];
    // Where a selection from one row to another began.
    private ExplorerNode? _anchor;
    private bool _marking;

    public bool HasSeveral => _marked.Count > 1;

    /// <summary>Everything that is selected, in the order it was chosen.</summary>
    public IReadOnlyList<ExplorerNode> SelectedNodes => HasSeveral ? _marked : SelectedNode is { } node ? [node] : [];

    /// <summary>Exactly two files are selected, which can be compared.</summary>
    public bool HasTwoFiles => _marked.Count == 2 && _marked.All(node => node.Kind == ExplorerNodeKind.File);

    public string SeveralLabel => $"{_marked.Count} items selected";

    /// <summary>What a drag that starts on a row takes along.</summary>
    public IReadOnlyList<ExplorerNode> DraggedWith(ExplorerNode node) => _marked.Contains(node) ? _marked : [node];

    public bool IsMarked(ExplorerNode node) => HasSeveral && _marked.Contains(node);

    /// <summary>Adds a row to the selection, or takes it out again.</summary>
    public void Toggle(ExplorerNode node)
    {
        if (!CanBeMarked(node))
        {
            SelectAlone(node);
            return;
        }
        var nodes = SelectedNodes.Where(CanBeMarked).ToList();
        if (!nodes.Remove(node)) nodes.Add(node);
        // The last one left stays selected.
        if (nodes.Count == 0) nodes.Add(node);
        Mark(nodes, nodes.Contains(node) ? node : nodes[^1]);
        _anchor = node;
    }

    /// <summary>Selects the rows from where the selection began to this one.</summary>
    public void ExtendTo(ExplorerNode node)
    {
        var rows = ShownRows(Nodes).ToList();
        var from = (_anchor ?? SelectedNode) is { } start ? rows.IndexOf(start) : -1;
        var to = rows.IndexOf(node);
        if (from < 0 || to < 0)
        {
            SelectAlone(node);
            return;
        }
        var anchor = rows[from];
        var nodes = rows.GetRange(Math.Min(from, to), Math.Abs(to - from) + 1).Where(CanBeMarked).ToList();
        Mark(nodes, node);
        _anchor = anchor;
    }

    /// <summary>Takes in the row above or below, or lets the last one go. Gives the rows from the root down to it, to scroll to.</summary>
    public IReadOnlyList<ExplorerNode> ExtendBy(int step)
    {
        var rows = ShownRows(Nodes).ToList();
        if (SelectedNode is not { } current || rows.IndexOf(current) is var at && (at < 0 || at + step < 0 || at + step >= rows.Count)) return [];
        var next = rows[at + step];
        ExtendTo(next);
        return StepsTo(Nodes, next) ?? [];
    }

    public void SelectAlone(ExplorerNode node)
    {
        Mark([], node);
        _anchor = node;
    }

    /// <summary>Leaves only the row the tree itself has selected.</summary>
    public void ForgetSeveral()
    {
        Mark([], SelectedNode);
        _anchor = null;
    }

    // A row chosen by a click, a key or the editor that came to the front. One that is part of the selection leaves it, for its menu.
    partial void OnSelectedNodeChanged(ExplorerNode? value)
    {
        if (_marking || value is not null && _marked.Contains(value)) return;
        Mark([], value);
        _anchor = value;
    }

    private void Mark(List<ExplorerNode> nodes, ExplorerNode? primary)
    {
        if (nodes.Count < 2) nodes = [];
        var before = _marked;
        _marked = nodes;
        foreach (var node in before.Except(nodes)) node.IsMarked = false;
        foreach (var node in nodes) node.IsMarked = true;
        if (!ReferenceEquals(SelectedNode, primary))
        {
            _marking = true;
            try
            {
                SelectedNode?.IsSelected = false;
                primary?.IsSelected = true;
                SelectedNode = primary;
            }
            finally
            {
                _marking = false;
            }
        }
        if (before.Count == 0 && nodes.Count == 0) return;
        OnPropertyChanged(nameof(HasSeveral));
        OnPropertyChanged(nameof(HasTwoFiles));
        OnPropertyChanged(nameof(SeveralLabel));
        OpenSeveralCommand.NotifyCanExecuteChanged();
    }

    // A tree built anew has other nodes for the same files.
    private void MarkAgain(IReadOnlyCollection<ExplorerNode> before)
    {
        if (before.Count < 2) return;
        var keys = before.Select(node => node.Key).ToHashSet(StringComparer.Ordinal);
        var nodes = ShownRows(Nodes).Where(node => keys.Contains(node.Key)).ToList();
        if (nodes.Count > 1) Mark(nodes, nodes.FirstOrDefault(node => node.IsSelected) ?? nodes[^1]);
    }

    private static bool CanBeMarked(ExplorerNode node) => node.Kind is ExplorerNodeKind.File or ExplorerNodeKind.Folder && node.Path.Length > 0;

    private static IEnumerable<ExplorerNode> ShownRows(IEnumerable<ExplorerNode> nodes) =>
        nodes.SelectMany(node => node.IsExpanded ? ShownRows(node.Children).Prepend(node) : [node]);

    private static IReadOnlyList<ExplorerNode>? StepsTo(IEnumerable<ExplorerNode> nodes, ExplorerNode target)
    {
        foreach (var node in nodes)
        {
            if (ReferenceEquals(node, target)) return [node];
            if (node.IsExpanded && StepsTo(node.Children, target) is { } rest) return [node, .. rest];
        }
        return null;
    }

    /// <summary>Opens every file that is selected; Enter does it.</summary>
    [RelayCommand(CanExecute = nameof(HasSeveral))]
    private Task OpenSeveralAsync() => _host.GuardAsync(async () =>
    {
        var files = SelectedNodes.Where(node => node.Kind == ExplorerNodeKind.File).Select(node => node.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (files.Length > 20 && !await _host.Dialogs.ConfirmAsync("Open", $"Open all {files.Length} files?")) return;
        foreach (var path in files) await _host.OpenDocumentAsync(path);
    });

    /// <param name="what">What to say was copied; null says nothing.</param>
    private void CopyLines(IEnumerable<string> lines, string? what)
    {
        var text = string.Join(Environment.NewLine, lines);
        if (text.Length == 0) return;
        if (!_clipboard.TrySetText(text)) _host.ReportStatus("Another application is using the clipboard. Try again.");
        else if (what is not null) _host.ReportStatus("Copied " + what);
    }

    // The paths of what is selected, each once: a file can be listed by several projects.
    private IReadOnlyList<string> SelectedPaths() =>
        SelectedNodes.Where(node => node.HasLocation).Select(node => node.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private string RelativePath(string path) =>
        Path.GetRelativePath(_host.WorkspacePath is { } workspace ? Path.GetDirectoryName(workspace)! : Path.GetDirectoryName(path)!, path);
}
