using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Adornments;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Popups;

/// <summary>
/// Shows something of an extension in a small window next to a text.
/// </summary>
internal sealed class PopupAgent : ISpaceReservationAgent
{
    private readonly EditorView _view;
    private readonly Popup _popup;
    private readonly ContentControl _frame;

    /// <summary>
    /// Prepares the window without showing it.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="span">The text.</param>
    /// <param name="style">Where the window goes, and when it closes.</param>
    /// <param name="content">What it shows.</param>
    public PopupAgent(EditorView view, ITrackingSpan span, PopupStyles style, UIElement content)
    {
        _view = view;
        Span = span;
        Style = style;
        _frame = new ContentControl { Content = content, Focusable = false };
        _popup = new Popup
        {
            AllowsTransparency = true,
            Child = _frame,
            PlacementTarget = view.Area.TextView,
            StaysOpen = true,
        };
        _popup.GotKeyboardFocus += (_, _) => GotFocus?.Invoke(this, EventArgs.Empty);
        _popup.LostKeyboardFocus += (_, _) => LostFocus?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc/>
    public event EventHandler? LostFocus;

    /// <inheritdoc/>
    public event EventHandler? GotFocus;

    /// <summary>
    /// The text.
    /// </summary>
    public ITrackingSpan Span { get; set; }

    /// <summary>
    /// Where the window goes, and when it closes.
    /// </summary>
    public PopupStyles Style { get; set; }

    /// <inheritdoc/>
    public bool IsMouseOver => _popup.IsMouseOver;

    /// <inheritdoc/>
    public bool HasFocus => _popup.IsKeyboardFocusWithin;

    /// <inheritdoc/>
    public Geometry? PositionAndDisplay(Geometry reservedSpace)
    {
        if (PlaceOfText() is not { } text)
        {
            return null;
        }

        _frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _frame.DesiredSize;
        var places = Places(text, size);
        var place = places.FirstOrDefault(place => !Overlaps(reservedSpace, place), places[0]);
        _popup.Placement = PlacementMode.Relative;
        _popup.HorizontalOffset = place.X;
        _popup.VerticalOffset = place.Y;
        _popup.IsOpen = true;

        return new RectangleGeometry(place);
    }

    /// <inheritdoc/>
    public void Hide() => _popup.IsOpen = false;

    /// <summary>
    /// The text in the coordinates of what is visible, or null when it isn't.
    /// </summary>
    public Rect? PlaceOfText()
    {
        var span = Span.GetSpan(_view.TextSnapshot);
        var lines = _view.TextViewLines;
        if (!lines.IntersectsBufferSpan(span))
        {
            return null;
        }

        var bounds = span.IsEmpty ? [lines.GetCharacterBounds(span.Start)] : lines.GetNormalizedTextBounds(span);
        var first = bounds[0];

        return new Rect(first.Left - _view.ViewportLeft, first.TextTop - _view.ViewportTop, span.IsEmpty ? 0 : first.Width, bounds.Last().TextBottom - first.TextTop);
    }

    private static bool Overlaps(Geometry reserved, Rect place)
    {
        var inner = Rect.Inflate(place, -1, -1);

        return !inner.IsEmpty && reserved.FillContainsWithDetail(new RectangleGeometry(inner)) != IntersectionDetail.Empty;
    }

    private List<Rect> Places(Rect text, Size size)
    {
        var isBeside = Style.HasFlag(PopupStyles.PositionLeftOrRight);
        var isEnd = Style.HasFlag(PopupStyles.RightOrBottomJustify);
        var x = isEnd ? text.Right - size.Width : text.Left;
        var y = isEnd ? text.Bottom - size.Height : text.Top;
        List<Rect> places = isBeside
            ? [new Rect(new Point(text.Right, y), size), new Rect(new Point(text.Left - size.Width, y), size)]
            : [new Rect(new Point(x, text.Bottom), size), new Rect(new Point(x, text.Top - size.Height), size)];
        if (Style.HasFlag(PopupStyles.PreferLeftOrTopPosition))
        {
            places.Reverse();
        }

        // What another window takes up already is left to it, as far as there is a place beyond.
        places.Add(new Rect(new Point(x, text.Bottom + size.Height), size));

        return places;
    }
}
