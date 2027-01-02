using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using WpfStudio.App.Features.Extensions.Contributed;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.App.Features.Extensions.Ide;

/// <summary>
/// The menus that extensions open themselves, with the commands that they have added.
/// </summary>
/// <param name="commands">The commands.</param>
/// <param name="window">The window.</param>
public sealed class IdeMenus(ContributedCommandsViewModel commands, Lazy<MainWindow> window) : IIdeMenus
{
    /// <inheritdoc/>
    public bool Show(string place, ScreenPoint point)
    {
        var target = window.Value;
        var at = target.PointFromScreen(new Point(point.X, point.Y));
        var menu = new ContextMenu
        {
            PlacementTarget = target,
            Placement = PlacementMode.RelativePoint,
            HorizontalOffset = at.X,
            VerticalOffset = at.Y
        };
        ContributedItems.SetPlace(menu, place);
        ContributedItems.Fill(menu, commands);
        if (menu.Items.Count == 0)
        {
            return false;
        }

        // The chosen command runs after the menu has closed, and before anything of a lower priority does.
        var waiting = new DispatcherFrame();
        menu.Closed += (_, _) => _ = target.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => waiting.Continue = false);
        menu.IsOpen = true;
        Dispatcher.PushFrame(waiting);

        return true;
    }
}
