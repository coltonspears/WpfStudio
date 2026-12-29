using System.ComponentModel;
using System.Windows;
using AvalonDock.Layout;
using WpfStudio.App.Features.Workbench;

namespace WpfStudio.App.Behaviors;

/// <summary>
/// Gives a group of tool panes the height the pane in front needs, and takes it back when a pane that needs less comes to the
/// front: a look at the designer does not leave Output half a window high. A height the user drags the group to is theirs and stays.
/// </summary>
/// <param name="available">The height of the docking area, or 0 while it is not known.</param>
internal sealed class LentHeights(Func<double> available)
{
    // The height each group had before, and the one it was given.
    private readonly Dictionary<LayoutAnchorablePane, (GridLength Before, double Given)> _lent = [];

    /// <summary>Room for a few tasks and the New task form beside them, for a query and what it found, for a failure and the tests around it, or for a picture of the page. 0 for no wish.</summary>
    private static double Wanted(string? id) => id switch
    {
        Workbenches.Tasks or Workbenches.Tests => 340,
        Workbenches.Debugger => 320,
        Workbenches.Database => 360,
        Workbenches.Designer => 500,
        Workbenches.LiveInspection => 420,
        _ => 0,
    };

    /// <summary>Makes the group at least as high as this pane wants it, but leaves the documents above it close to half of a small window.</summary>
    public void Give(LayoutAnchorablePane group, string? id)
    {
        if (_lent.TryGetValue(group, out var loan) && !Stands(group, loan.Given))
        {
            Forget(group);
            loan = default;
        }
        var before = loan.Given > 0 ? loan.Before : group.DockHeight;
        var wanted = available() is > 0 and var height ? Math.Min(Wanted(id), height * 0.55) : Wanted(id);
        if (wanted <= 0 || before.IsAbsolute && before.Value >= wanted)
        {
            if (loan.Given <= 0) return;
            Forget(group);
            group.DockHeight = before;
            return;
        }
        if (loan.Given <= 0) group.PropertyChanged += GroupChanged;
        _lent[group] = (before, wanted);
        if (!Stands(group, wanted)) group.DockHeight = new GridLength(wanted);
    }

    /// <summary>The height the group has when nothing is lent to it.</summary>
    public GridLength OwnHeight(LayoutAnchorablePane group) => _lent.TryGetValue(group, out var loan) && Stands(group, loan.Given) ? loan.Before : group.DockHeight;

    /// <summary>Does something, such as saving the layout, with every group at its own height.</summary>
    public void AtOwnHeight(Action action)
    {
        var lent = _lent.Where(loan => Stands(loan.Key, loan.Value.Given)).ToArray();
        foreach (var (group, loan) in lent) group.DockHeight = loan.Before;
        try
        {
            action();
        }
        finally
        {
            foreach (var (group, loan) in lent) group.DockHeight = new GridLength(loan.Given);
        }
    }

    /// <summary>The layout was replaced by another.</summary>
    public void ForgetAll()
    {
        foreach (var group in _lent.Keys.ToArray()) Forget(group);
    }

    private static bool Stands(LayoutAnchorablePane group, double height) => group.DockHeight.IsAbsolute && Math.Abs(group.DockHeight.Value - height) < 1;

    private void Forget(LayoutAnchorablePane group)
    {
        if (_lent.Remove(group)) group.PropertyChanged -= GroupChanged;
    }

    private void GroupChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(LayoutAnchorablePane.SelectedContentIndex) && sender is LayoutAnchorablePane { SelectedContent: { } front } group) Give(group, front.ContentId);
    }
}
