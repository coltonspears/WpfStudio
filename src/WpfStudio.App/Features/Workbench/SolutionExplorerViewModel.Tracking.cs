using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Features.Workbench;

/// <summary>Following the active editor in the tree, and folding the tree.</summary>
public sealed partial class SolutionExplorerViewModel
{
    /// <summary>The tree selects the file of the editor that comes to the front.</summary>
    [ObservableProperty]
    public partial bool TracksActiveFile { get; set; }

    /// <summary>
    /// A node was selected from outside the tree; these are the nodes from the root down to it. The tree builds rows only for what is
    /// on screen, so it has to be told where to scroll.
    /// </summary>
    internal event Action<IReadOnlyList<ExplorerNode>>? Revealed;

    /// <summary>
    /// Selects the file of the active editor. Unlike <see cref="Reveal"/> it leaves the tree as the user arranged it: a filter stays,
    /// and a project that is hidden stays hidden.
    /// </summary>
    public void Track(string? path)
    {
        if (!TracksActiveFile || IsFiltered || string.IsNullOrEmpty(path)) return;
        if (string.Equals(SelectedNode?.Path, path, StringComparison.OrdinalIgnoreCase)) return;
        SelectAndShow(path);
    }

    /// <summary>Closes every project and folder. The solution stays open, and so do its solution folders.</summary>
    [RelayCommand]
    private void CollapseAll()
    {
        foreach (var node in Nodes) Collapse(node);
        // The folder itself stays open, as the solution does.
        if (ShowsFolder && Nodes is [var folder, ..]) folder.IsExpanded = true;

        static void Collapse(ExplorerNode node)
        {
            foreach (var child in node.Children) Collapse(child);
            if (node.Kind is not (ExplorerNodeKind.Solution or ExplorerNodeKind.SolutionFolder)) node.IsExpanded = false;
        }
    }

    private bool SelectAndShow(string path)
    {
        var steps = Patch.SelectPath(path, null);
        if (steps.Count == 0) return false;
        if (SelectedNode is { } before && !ReferenceEquals(before, steps[^1])) before.IsSelected = false;
        SelectedNode = steps[^1];
        Revealed?.Invoke(steps);
        return true;
    }
}
