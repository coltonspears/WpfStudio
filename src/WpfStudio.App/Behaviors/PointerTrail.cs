using System.Windows;

namespace WpfStudio.App.Behaviors;

/// <summary>
/// Where the pointer was in the last moment, which tells where it is going. One step of a mouse is a pixel or two and says little
/// about that, above all when the hand is slow.
/// </summary>
internal sealed class PointerTrail(TimeProvider time)
{
    private static readonly TimeSpan Moment = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// How far beside the submenu a pointer may be aiming, in pixels.
    /// </summary>
    private const double Tolerance = 16;

    private readonly Queue<Step> _steps = [];
    private Point _now;

    /// <summary>
    /// Adds the pointer's position as it is now.
    /// </summary>
    public void Add(Point position)
    {
        var now = time.GetTimestamp();
        _now = position;
        _steps.Enqueue(new Step(position, now));

        // The last step from before the moment stays: the pointer was still there when the moment began.
        while (_steps.Count > 1 && time.GetElapsedTime(_steps.ElementAt(1).Time, now) >= Moment)
        {
            _steps.Dequeue();
        }
    }

    /// <summary>
    /// Whether the pointer is going to a menu that is beside it: carried on, the line it draws meets the menu's nearer edge.
    /// </summary>
    public bool LeadsTo(Rect menu)
    {
        if (_steps.Count == 0)
        {
            return false;
        }

        if (menu.Contains(_now))
        {
            return true;
        }

        var start = _steps.Peek().Position;
        bool isRightOfPointer = start.X <= menu.Left;
        bool isLeftOfPointer = start.X >= menu.Right;
        if (!isRightOfPointer && !isLeftOfPointer)
        {
            return false;
        }

        double toEdge = isRightOfPointer ? menu.Left - start.X : menu.Right - start.X;
        double moved = _now.X - start.X;
        if (moved * (isRightOfPointer ? 1 : -1) <= 0)
        {
            return false;
        }

        double heightAtEdge = start.Y + ((_now.Y - start.Y) * toEdge / moved);

        return heightAtEdge >= menu.Top - Tolerance
            && heightAtEdge <= menu.Bottom + Tolerance;
    }

    private readonly record struct Step(Point Position, long Time);
}
