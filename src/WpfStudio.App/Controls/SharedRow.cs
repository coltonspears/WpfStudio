using System.Windows;
using System.Windows.Controls;

namespace WpfStudio.App.Controls;

/// <summary>
/// Two parts of a row that share its width, the second at the right edge. Both are whole while they fit. When they do not, the
/// second gives way first, down to <see cref="Reserved"/>, and the first after it.
/// </summary>
public sealed class SharedRow : Panel
{
    /// <summary>What the second part keeps when the first needs the room.</summary>
    public double Reserved { get; set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (InternalChildren is not [UIElement first, UIElement second]) return default;
        var whole = new Size(double.PositiveInfinity, availableSize.Height);
        first.Measure(whole);
        second.Measure(whole);
        double wanted = first.DesiredSize.Width + second.DesiredSize.Width;
        if (wanted > availableSize.Width)
        {
            double right = Math.Min(second.DesiredSize.Width, Math.Max(Reserved, availableSize.Width - first.DesiredSize.Width));
            right = Math.Min(right, availableSize.Width);
            second.Measure(new Size(right, availableSize.Height));
            first.Measure(new Size(availableSize.Width - right, availableSize.Height));
        }
        return new Size(Math.Min(wanted, availableSize.Width), Math.Max(first.DesiredSize.Height, second.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (InternalChildren is not [UIElement first, UIElement second]) return finalSize;
        double right = Math.Min(second.DesiredSize.Width, finalSize.Width);
        second.Arrange(new Rect(finalSize.Width - right, 0, right, finalSize.Height));
        first.Arrange(new Rect(0, 0, finalSize.Width - right, finalSize.Height));
        return finalSize;
    }
}
