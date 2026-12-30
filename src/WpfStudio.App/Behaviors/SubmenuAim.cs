using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace WpfStudio.App.Behaviors;

/// <summary>
/// Follows the pointer from an entry to the submenu it opened. The straight way there often crosses the entries below, and those wait
/// for as long as the pointer is still coming closer.
/// </summary>
internal sealed class SubmenuAim
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMilliseconds(50);

    private readonly MenuItem _header;
    private readonly IMenuPointer _pointer;
    private readonly PointerTrail _trail;
    private readonly DispatcherTimer _check;
    private MenuItem? _waiting;

    public SubmenuAim(MenuItem header, IMenuPointer pointer, TimeProvider time)
    {
        _header = header;
        _pointer = pointer;
        _trail = new PointerTrail(time);
        _check = new DispatcherTimer(DispatcherPriority.Input, header.Dispatcher)
        {
            Interval = CheckInterval
        };
        _check.Tick += (_, _) => Check();
    }

    /// <summary>
    /// Takes note of where the pointer is.
    /// </summary>
    public void Follow() => _trail.Add(_pointer.PositionOnScreen(_header));

    /// <summary>
    /// Whether an entry the pointer has come over is only on its way to the submenu. Such an entry is entered later, if the pointer
    /// stays on it.
    /// </summary>
    public bool IsPassing(MenuItem entry)
    {
        Follow();
        if (!IsOnItsWay())
        {
            Stop();

            return false;
        }

        _waiting = entry;
        _check.Start();

        return true;
    }

    private void Check()
    {
        if (_waiting is not { IsMouseOver: true } entry || !_header.IsSubmenuOpen)
        {
            Stop();

            return;
        }

        Follow();
        if (IsOnItsWay())
        {
            return;
        }

        Stop();
        entry.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
        {
            RoutedEvent = Mouse.MouseEnterEvent
        });
    }

    private void Stop()
    {
        _check.Stop();
        _waiting = null;
    }

    private bool IsOnItsWay()
    {
        if (_header.Template?.FindName("PART_Popup", _header) is not Popup { Child: FrameworkElement submenu }
            || PresentationSource.FromVisual(submenu) is null)
        {
            return false;
        }

        var topLeft = submenu.PointToScreen(new Point());
        var bottomRight = submenu.PointToScreen(new Point(submenu.ActualWidth, submenu.ActualHeight));

        return _trail.LeadsTo(new Rect(topLeft, bottomRight));
    }
}
