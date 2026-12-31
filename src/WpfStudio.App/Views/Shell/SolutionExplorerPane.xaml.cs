using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Views.Shell;

public partial class SolutionExplorerPane : UserControl
{
    private SolutionExplorerViewModel? _explorer;
    /// <summary>What to scroll to once the pane is on screen, from the root down.</summary>
    private IReadOnlyList<ExplorerNode>? _revealed;

    public SolutionExplorerPane()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach((DataContext as ShellViewModel)?.Explorer);
        IsVisibleChanged += (_, _) => ScrollSoon();
    }

    /// <summary>Typing filters the list of projects as soon as it opens.</summary>
    private void FocusProjectFilter(object? sender, EventArgs e) => ProjectFilter.Focus();

    private void PrepareMenu(object sender, ContextMenuEventArgs e)
    {
        // Files may have been copied in File Explorer since the menu was open last.
        _explorer?.RefreshFileClipboard();
        if (_explorer is not { HasSeveral: true }) return;
        e.Handled = true;
        var menu = (ContextMenu)FindResource("SeveralMenu");
        menu.PlacementTarget = ExplorerTree;
        // Opened with the keyboard, it goes to the row that has it.
        var isAtPointer = e.CursorLeft >= 0;
        menu.Placement = isAtPointer ? PlacementMode.MousePoint : PlacementMode.Bottom;
        if (!isAtPointer && Keyboard.FocusedElement is TreeViewItem row) menu.PlacementRectangle = new Rect(row.TranslatePoint(new Point(24, 0), ExplorerTree), new Size(1, 26));
        else menu.PlacementRectangle = Rect.Empty;
        menu.IsOpen = true;
    }

    private void Attach(SolutionExplorerViewModel? explorer)
    {
        if (_explorer is not null) _explorer.Revealed -= Reveal;
        _explorer = explorer;
        if (_explorer is not null) _explorer.Revealed += Reveal;
    }

    private void Reveal(IReadOnlyList<ExplorerNode> steps)
    {
        _revealed = steps;
        ScrollSoon();
    }

    // Once the rows of what was just expanded are there.
    private void ScrollSoon()
    {
        if (_revealed is not null && IsVisible) _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, ScrollToRevealed);
    }

    private void ScrollToRevealed()
    {
        if (_revealed is not { } steps || !IsVisible) return;
        _revealed = null;
        ItemsControl level = ExplorerTree;
        foreach (var step in steps)
        {
            if (level.ItemContainerGenerator.ContainerFromItem(step) is null)
            {
                // Rows out of sight are not built: ask for this one's.
                level.UpdateLayout();
                var index = level.Items.IndexOf(step);
                if (index < 0) return;
                if (ItemsHostOf(level) is VirtualizingPanel panel) panel.BringIndexIntoViewPublic(index);
                level.UpdateLayout();
            }
            if (level.ItemContainerGenerator.ContainerFromItem(step) is not TreeViewItem row) return;
            level = row;
        }
        // The row's own line, not everything below it.
        level.BringIntoView(new Rect(0, 0, 1, Math.Min(24, level.ActualHeight)));
    }

    private static Panel? ItemsHostOf(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is Panel { IsItemsHost: true } panel) return panel;
            if (ItemsHostOf(child) is { } found) return found;
        }
        return null;
    }
}
